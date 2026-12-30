using System.Diagnostics;
using System.Text.Json;
using Docker.DotNet.Models;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;

namespace PTScheduler.Portal.Services;

public class UpdateService(
    IConfiguration config,
    IDbContextFactory<PortalDbContext> dbFactory,
    SiteSettingsService siteSettings,
    TenantService tenants,
    DockerService docker,
    ILogger<UpdateService> logger)
{
    private static readonly HttpClient _http = new()
    {
        DefaultRequestHeaders = { UserAgent = { new System.Net.Http.Headers.ProductInfoHeaderValue("PTScheduler-Portal", "1.0") } },
        Timeout = TimeSpan.FromSeconds(15)
    };

    private string RepoDir => config.GetValue<string>("Portal:RepoDir") ?? "/opt/ptscheduler/repo";
    private string TenantImage => config.GetValue<string>("Portal:TenantImage") ?? "ptscheduler-web:latest";
    private string PortalContainerName => config.GetValue<string>("Portal:ContainerName") ?? "ptportal";
    private string PortalImage => config.GetValue<string>("Portal:PortalImage") ?? "ptportal:latest";

    private async Task<(string Owner, string Repo, string Branch, string? Token)> GetGitHubConfigAsync()
    {
        var s = await siteSettings.GetAllAsync(
            SiteSettingsService.Keys.GithubOwner,
            SiteSettingsService.Keys.GithubRepo,
            SiteSettingsService.Keys.GithubBranch,
            SiteSettingsService.Keys.GithubToken);

        var owner = s[SiteSettingsService.Keys.GithubOwner];
        var repo = s[SiteSettingsService.Keys.GithubRepo];
        var branch = s[SiteSettingsService.Keys.GithubBranch];
        var token = s[SiteSettingsService.Keys.GithubToken];

        if (string.IsNullOrWhiteSpace(branch))
            branch = Environment.GetEnvironmentVariable("PTS_BUILD_BRANCH") ?? "master";

        return (owner, repo, branch, string.IsNullOrWhiteSpace(token) ? null : token);
    }

    public async Task<VersionInfo> GetCurrentAsync()
    {
        var (_, _, branch, _) = await GetGitHubConfigAsync();
        return new VersionInfo
        {
            Commit = Environment.GetEnvironmentVariable("PTS_BUILD_COMMIT") ?? "unknown",
            BuildTime = Environment.GetEnvironmentVariable("PTS_BUILD_TIME") ?? "unknown",
            Branch = branch
        };
    }

    public VersionInfo GetCurrent()
    {
        return new VersionInfo
        {
            Commit = Environment.GetEnvironmentVariable("PTS_BUILD_COMMIT") ?? "unknown",
            BuildTime = Environment.GetEnvironmentVariable("PTS_BUILD_TIME") ?? "unknown",
            Branch = Environment.GetEnvironmentVariable("PTS_BUILD_BRANCH") ?? "master"
        };
    }

    public async Task<RemoteInfo?> CheckRemoteAsync()
    {
        try
        {
            var (owner, repo, branch, token) = await GetGitHubConfigAsync();
            var url = $"https://api.github.com/repos/{owner}/{repo}/commits/{branch}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrEmpty(token))
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

            using var resp = await _http.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
            {
                logger.LogWarning("GitHub API returned {Status} for {Url}", (int)resp.StatusCode, url);
                return null;
            }

            var body = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);

            var root = doc.RootElement;
            return new RemoteInfo
            {
                Commit = root.GetProperty("sha").GetString() ?? "",
                Message = root.GetProperty("commit").GetProperty("message").GetString() ?? "",
                Author = root.GetProperty("commit").GetProperty("author").GetProperty("name").GetString() ?? "",
                Date = root.GetProperty("commit").GetProperty("author").GetProperty("date").GetString() ?? ""
            };
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "GitHub check failed");
            return null;
        }
    }

    /// <summary>
    /// Czy między wersją renderera a <paramref name="target"/> zmieniło się coś w studio/ (kod renderera).
    /// Najpierw lokalne repozytorium, potem porównanie przez GitHuba; null = nie wiadomo.
    /// Dzięki temu zmiany samego Portalu nie każą przebudowywać renderera.
    /// </summary>
    public async Task<bool?> StudioChangedAsync(string rendererCommit, string target)
    {
        if (!IsSha(rendererCommit) || !IsSha(target)) return null;
        if (target.StartsWith(rendererCommit, StringComparison.OrdinalIgnoreCase) || rendererCommit.StartsWith(target, StringComparison.OrdinalIgnoreCase)) return false;
        if (Directory.Exists(RepoDir))
        {
            try
            {
                var (ok, output) = await RunAsync("git", $"diff --name-only {rendererCommit} {target} --", RepoDir);
                if (ok) return TouchesStudio(output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
            catch { /* brak gita albo nieznany commit — spróbuj przez GitHuba */ }
        }
        try
        {
            var (owner, repo, _, token) = await GetGitHubConfigAsync();
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{owner}/{repo}/compare/{rendererCommit}...{target}");
            req.Headers.UserAgent.ParseAdd("Hantly-Portal");
            if (!string.IsNullOrEmpty(token))
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            using var resp = await _http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            if (!doc.RootElement.TryGetProperty("files", out var files)) return null;
            return TouchesStudio(files.EnumerateArray().Select(f => f.TryGetProperty("filename", out var n) ? n.GetString() ?? "" : ""));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>Czy lista zmienionych plików dotyczy renderera (katalog studio/ albo jego wpis w .dockerignore).</summary>
    public static bool TouchesStudio(IEnumerable<string> files) =>
        files.Any(f => f.StartsWith("studio/", StringComparison.Ordinal) || f == ".dockerignore");

    private static bool IsSha(string s) => s.Length is >= 7 and <= 40 && s.All(Uri.IsHexDigit);

    public async Task<(bool Ok, string Message)> TestConnectionAsync()
    {
        try
        {
            var (owner, repo, branch, token) = await GetGitHubConfigAsync();
            var url = $"https://api.github.com/repos/{owner}/{repo}/commits/{branch}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrEmpty(token))
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

            using var resp = await _http.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
            {
                var status = (int)resp.StatusCode;
                var hint = status switch
                {
                    401 => "Token jest nieprawidłowy lub wygasł.",
                    403 => "Token nie ma uprawnień do tego repozytorium.",
                    404 => $"Repo '{owner}/{repo}' lub branch '{branch}' nie istnieje, albo brak tokenu dla prywatnego repo.",
                    _ => $"Nieoczekiwany status HTTP."
                };
                return (false, $"HTTP {status} — {hint}");
            }

            var body = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            var sha = doc.RootElement.GetProperty("sha").GetString() ?? "";
            var msg = doc.RootElement.GetProperty("commit").GetProperty("message").GetString() ?? "";
            var shortMsg = msg.Length > 60 ? msg[..60] + "…" : msg;

            return (true, $"Połączono! Najnowszy commit: {sha[..7]} — {shortMsg}");
        }
        catch (TaskCanceledException)
        {
            return (false, "Timeout — GitHub API nie odpowiedziało w 15 sekund.");
        }
        catch (Exception ex)
        {
            return (false, $"Błąd: {ex.Message}");
        }
    }

    public bool IsBehind(VersionInfo current, RemoteInfo? remote) =>
        remote is not null
        && !string.IsNullOrEmpty(remote.Commit)
        && current.Commit != "unknown"
        && !remote.Commit.StartsWith(current.Commit)
        && !current.Commit.StartsWith(remote.Commit);

    public async Task<VersionInfo> GetTenantBuildAsync()
    {
        var s = await siteSettings.GetAllAsync(
            SiteSettingsService.Keys.LastTenantBuildCommit,
            SiteSettingsService.Keys.LastTenantBuildTime);
        var (_, _, branch, _) = await GetGitHubConfigAsync();
        return new VersionInfo
        {
            Commit = s[SiteSettingsService.Keys.LastTenantBuildCommit] ?? "unknown",
            BuildTime = s[SiteSettingsService.Keys.LastTenantBuildTime] ?? "unknown",
            Branch = branch
        };
    }

    public async Task SaveTenantBuildInfoAsync(string? commit)
    {
        var c = string.IsNullOrWhiteSpace(commit) ? "unknown" : commit.Trim();
        var now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        await siteSettings.SetAsync(SiteSettingsService.Keys.LastTenantBuildCommit, c);
        await siteSettings.SetAsync(SiteSettingsService.Keys.LastTenantBuildTime, now);
    }

    public async Task<VersionInfo?> GetLocalRepoHeadAsync()
    {
        if (!Directory.Exists(RepoDir)) return null;
        try
        {
            var (ok, sha) = await RunAsync("git", "rev-parse HEAD", RepoDir);
            if (!ok) return null;
            var (_, logOut) = await RunAsync("git", "log -1 --format=%s", RepoDir);
            var (_, dateOut) = await RunAsync("git", "log -1 --format=%ci", RepoDir);
            var (_, branchOut) = await RunAsync("git", "rev-parse --abbrev-ref HEAD", RepoDir);
            return new VersionInfo
            {
                Commit = sha.Trim(),
                BuildTime = dateOut.Trim(),
                Branch = branchOut.Trim(),
                Message = logOut.Trim()
            };
        }
        catch { return null; }
    }

    public bool IsRepoBehindRemote(VersionInfo? repoHead, RemoteInfo? remote)
    {
        if (repoHead is null || remote is null) return false;
        if (string.IsNullOrEmpty(remote.Commit) || repoHead.Commit == "unknown") return false;
        return !remote.Commit.StartsWith(repoHead.Commit)
            && !repoHead.Commit.StartsWith(remote.Commit);
    }

    public bool IsTenantBehindRepo(VersionInfo tenantBuild, VersionInfo? repoHead)
    {
        if (repoHead is null) return false;
        if (tenantBuild.Commit == "unknown") return true;
        return !repoHead.Commit.StartsWith(tenantBuild.Commit)
            && !tenantBuild.Commit.StartsWith(repoHead.Commit);
    }

    public async Task<UpgradeResult> UpgradePortalAsync()
    {
        var log = new List<string>();
        try
        {
            var (_, _, branch, _) = await GetGitHubConfigAsync();

            if (!Directory.Exists(RepoDir))
                return new UpgradeResult(false,
                    $"Katalog repo '{RepoDir}' nie zamontowany. Dodaj -v /mnt/user/appdata/ptscheduler-repo:/opt/ptscheduler/repo",
                    log);

            var (fetchOk, fetchOut) = await RunAsync("git", "fetch origin", RepoDir);
            log.Add($"git fetch: {(fetchOk ? "OK" : "FAIL")}");
            log.Add(fetchOut);
            if (!fetchOk) return new UpgradeResult(false, "git fetch nie powiódł się", log);

            var (pullOk, pullOut) = await RunAsync("git", $"pull origin {branch}", RepoDir);
            log.Add($"git pull origin {branch}: {(pullOk ? "OK" : "FAIL")}");
            log.Add(pullOut);
            if (!pullOk) return new UpgradeResult(false, "git pull nie powiódł się", log);

            var (commitOk, commitOut) = await RunAsync("git", "rev-parse HEAD", RepoDir);
            var newCommit = commitOk ? commitOut.Trim() : "unknown";
            var now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");

            log.Add("→ Building portal image (ptportal:pending)...");
            var (buildOk, buildOut) = await RunAsync("docker",
                $"build --build-arg BUILD_COMMIT={newCommit} --build-arg BUILD_TIME={now} --build-arg BUILD_BRANCH={branch} -t ptportal:pending -f PTScheduler.Portal/Dockerfile .",
                RepoDir, timeoutMinutes: 20);
            log.Add(buildOut);
            if (!buildOk) return new UpgradeResult(false, "Build portalu nie powiódł się", log);
            log.Add("✓ ptportal:pending zbudowany");

            var self = await docker.InspectAsync(PortalContainerName);
            if (self is null)
                return new UpgradeResult(false,
                    $"Nie mogę zinspekcjonować kontenera '{PortalContainerName}'. Sprawdź Portal:ContainerName.", log);

            log.Add($"✓ Zinspekcjonowałem kontener {PortalContainerName}");
            log.Add("→ Uruchamiam pomocnika-restartera (5 sekund opóźnienia)...");

            // Serialize current portal config as docker run flags for the helper.
            // PTS_BUILD_* is excluded on purpose — those come baked into the new image via
            // --build-arg above, and an explicit `-e PTS_BUILD_COMMIT=<old value>` here would
            // silently override them, making the "current version" badge never advance past
            // whatever commit the portal happened to be built at originally.
            var envArgs = string.Join(" ",
                self.Config.Env
                    .Where(e => !e.StartsWith("PTS_BUILD_", StringComparison.Ordinal))
                    .Select(e => $"-e {ShellQuote(e)}"));
            var bindArgs = self.HostConfig.Binds is null ? "" :
                string.Join(" ", self.HostConfig.Binds.Select(b => $"-v {ShellQuote(b)}"));
            var netMode = self.HostConfig.NetworkMode ?? "bridge";
            var restart = self.HostConfig.RestartPolicy?.Name.ToString().ToLowerInvariant() ?? "unless-stopped";
            var portArgs = "";
            if (netMode != "host" && self.HostConfig.PortBindings is not null)
            {
                var parts = new List<string>();
                foreach (var (containerPort, bindings) in self.HostConfig.PortBindings)
                {
                    if (bindings is null) continue;
                    foreach (var b in bindings)
                    {
                        var hostPort = string.IsNullOrEmpty(b.HostPort) ? "" : b.HostPort;
                        var proto = containerPort.Split('/').Last();
                        var num = containerPort.Split('/')[0];
                        parts.Add($"-p {hostPort}:{num}/{proto}");
                    }
                }
                portArgs = string.Join(" ", parts);
            }

            var runCmd = $"docker run -d --name {PortalContainerName} --network {netMode} --restart {restart} {envArgs} {bindArgs} {portArgs} {PortalImage}";

            var script =
                "set -e\n" +
                "sleep 5\n" +
                $"docker tag {PortalImage} ptportal:previous 2>/dev/null || true\n" +
                $"docker stop {PortalContainerName} 2>/dev/null || true\n" +
                $"docker rm {PortalContainerName} 2>/dev/null || true\n" +
                $"docker tag ptportal:pending {PortalImage}\n" +
                $"{runCmd}\n" +
                "sleep 12\n" +
                $"if ! docker inspect --format='{{{{.State.Running}}}}' {PortalContainerName} 2>/dev/null | grep -q true; then\n" +
                $"  echo 'New container failed — rolling back to ptportal:previous'\n" +
                $"  docker stop {PortalContainerName} 2>/dev/null || true\n" +
                $"  docker rm {PortalContainerName} 2>/dev/null || true\n" +
                $"  docker tag ptportal:previous {PortalImage}\n" +
                $"  {runCmd}\n" +
                "fi\n" +
                "docker rmi ptportal:pending 2>/dev/null || true\n";

            log.Add("→ Sprawdzam obraz docker:cli dla pomocnika-restartera...");
            await docker.EnsureImagePulledAsync("docker:cli");

            var helperName = $"ptportal-upgrader-{DateTime.UtcNow:yyyyMMddHHmmss}";
            await docker.StartDetachedAsync(new CreateContainerParameters
            {
                Name = helperName,
                Image = "docker:cli",
                Cmd = new List<string> { "sh", "-c", script },
                HostConfig = new HostConfig
                {
                    AutoRemove = true,
                    Binds = new List<string> { "/var/run/docker.sock:/var/run/docker.sock" },
                    NetworkMode = "bridge"
                }
            });

            log.Add($"✓ Restarter '{helperName}' uruchomiony. Portal zostanie zrestartowany za 5 sekund.");
            return new UpgradeResult(true,
                "Portal zaraz się zrestartuje. Odczekaj 10-20 sekund i odśwież stronę.",
                log);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Portal upgrade failed");
            log.Add($"✖ Wyjątek: {ex.Message}");
            return new UpgradeResult(false, ex.Message, log);
        }
    }

    private static string ShellQuote(string s) => "'" + s.Replace("'", "'\\''") + "'";

    public async Task<UpgradeResult> RunUpgradeAsync(bool rebuildTenantImage, bool reprovisionTenants)
    {
        var log = new List<string>();
        var ok = true;

        try
        {
            var (_, _, branch, _) = await GetGitHubConfigAsync();

            if (!Directory.Exists(RepoDir))
            {
                return new UpgradeResult(false,
                    $"Katalog repo '{RepoDir}' nie istnieje w kontenerze. Zamontuj wolumin z hosta na /opt/ptscheduler/repo.",
                    log);
            }

            log.Add($"→ Repo: {RepoDir}");

            var (fetchOk, fetchOut) = await RunAsync("git", $"fetch origin", RepoDir);
            log.Add($"git fetch: {(fetchOk ? "OK" : "FAIL")}");
            log.Add(fetchOut);
            if (!fetchOk) return new UpgradeResult(false, "git fetch nie powiódł się", log);

            var (pullOk, pullOut) = await RunAsync("git", $"pull origin {branch}", RepoDir);
            log.Add($"git pull origin {branch}: {(pullOk ? "OK" : "FAIL")}");
            log.Add(pullOut);
            if (!pullOk) return new UpgradeResult(false, "git pull nie powiódł się", log);

            if (rebuildTenantImage)
            {
                log.Add($"→ Zachowuję poprzedni obraz jako {TenantImage.Replace(":latest", ":previous")}...");
                await RunAsync("docker", $"tag {TenantImage} {TenantImage.Replace(":latest", ":previous")}", RepoDir);

                log.Add("→ Building tenant image: ptscheduler-web:latest");
                // Wstrzykujemy wersję do obrazu (commit/czas/branch), żeby apka
                // trenera mogła ją pokazać w panelu admina i dało się potwierdzić,
                // że wgrany jest właściwy build. Dockerfile: ARG BUILD_COMMIT itd.
                var (headOk, headSha) = await RunAsync("git", "rev-parse HEAD", RepoDir);
                var buildCommit = headOk ? headSha.Trim() : "unknown";
                var buildTime = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
                var (buildOk, buildOut) = await RunAsync("docker",
                    $"build --build-arg BUILD_COMMIT={buildCommit} --build-arg BUILD_TIME={buildTime} " +
                    $"--build-arg BUILD_BRANCH={branch} -t {TenantImage} .", RepoDir, timeoutMinutes: 20);
                log.Add(buildOut);
                if (!buildOk)
                {
                    ok = false;
                    log.Add("✖ Build obrazu trenera nie powiódł się — przywracam poprzedni obraz.");
                    await RunAsync("docker", $"tag {TenantImage.Replace(":latest", ":previous")} {TenantImage}", RepoDir);
                    return new UpgradeResult(false, "docker build zakończył się błędem", log);
                }
                log.Add("✓ Nowy obraz trenera zbudowany");

                var (commitOk2, builtCommit) = await RunAsync("git", "rev-parse HEAD", RepoDir);
                if (commitOk2)
                {
                    var trimmed = builtCommit.Trim();
                    var now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
                    await siteSettings.SetAsync(SiteSettingsService.Keys.LastTenantBuildCommit, trimmed);
                    await siteSettings.SetAsync(SiteSettingsService.Keys.LastTenantBuildTime, now);
                    log.Add($"✓ Zapisano wersję: {trimmed[..7]}");
                }
            }

            if (reprovisionTenants)
            {
                await using var db = dbFactory.CreateDbContext();
                var active = await db.Tenants
                    .AsNoTracking()
                    .Where(t => t.Status == Entities.TenantStatus.Active)
                    .ToListAsync();

                log.Add($"→ Reprovisioning {active.Count} aktywnych trenerów...");
                foreach (var t in active)
                {
                    var (reOk, reMsg) = await tenants.ReprovisionWebAsync(t.Id);
                    log.Add($"  {(reOk ? "✓" : "✖")} {t.Slug}: {reMsg}");
                    if (!reOk) ok = false;
                }
            }

            return new UpgradeResult(ok,
                ok ? "Upgrade zakończony pomyślnie" : "Upgrade zakończony z błędami — sprawdź log",
                log);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Upgrade failed");
            log.Add($"✖ Wyjątek: {ex.Message}");
            return new UpgradeResult(false, ex.Message, log);
        }
    }

    private static async Task<(bool Success, string Output)> RunAsync(
        string file, string args, string workingDir, int timeoutMinutes = 5)
    {
        var psi = new ProcessStartInfo
        {
            FileName = file,
            Arguments = args,
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        try
        {
            using var p = Process.Start(psi);
            if (p is null) return (false, "process failed to start");

            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(timeoutMinutes));
            var stdout = await p.StandardOutput.ReadToEndAsync(cts.Token);
            var stderr = await p.StandardError.ReadToEndAsync(cts.Token);
            await p.WaitForExitAsync(cts.Token);

            var output = stdout + (string.IsNullOrEmpty(stderr) ? "" : "\n[stderr]\n" + stderr);
            return (p.ExitCode == 0, output);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    // ── Guardian integration ───────────────────────────────────

    private static readonly HttpClient _guardianHttp = new() { Timeout = TimeSpan.FromSeconds(30) };

    private async Task<(string Url, string Secret)> GetGuardianConfigAsync()
    {
        var s = await siteSettings.GetAllAsync(
            SiteSettingsService.Keys.GuardianUrl,
            SiteSettingsService.Keys.GuardianSecret);

        // Konfiguracja serwera (.env.prod → Portal__Guardian*) ma pierwszeństwo przed bazą: po przeprowadzce
        // baza przychodzi z kopii innego serwera i zawiera tamtejszy adres i sekret — Guardian by je odrzucił.
        var url = FirstSet(config.GetValue<string>("Portal:GuardianUrl"), Environment.GetEnvironmentVariable("GUARDIAN_URL"),
            s[SiteSettingsService.Keys.GuardianUrl], "http://ptguardian:9090");
        var secret = FirstSet(config.GetValue<string>("Portal:GuardianSecret"), Environment.GetEnvironmentVariable("GUARDIAN_SECRET"),
            s[SiteSettingsService.Keys.GuardianSecret], "");

        return (url.TrimEnd('/'), secret);
    }

    private static string FirstSet(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? "";

    private async Task<string?> CallGuardianAsync(HttpMethod method, string path)
    {
        var (url, secret) = await GetGuardianConfigAsync();
        using var req = new HttpRequestMessage(method, $"{url}{path}");
        req.Headers.Add("X-Guardian-Secret", secret);
        try
        {
            using var resp = await _guardianHttp.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadAsStringAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Guardian call failed: {Path}", path);
            return null;
        }
    }

    public async Task<GuardianStatusDto?> GetGuardianStatusAsync()
    {
        var json = await CallGuardianAsync(HttpMethod.Get, "/api/status");
        if (json is null) return null;
        return JsonSerializer.Deserialize<GuardianStatusDto>(json, _jsonOpts);
    }

    public Task<GuardianStartResponse?> StartPortalUpgradeViaGuardianAsync() =>
        StartGuardianJobAsync("/api/upgrade/portal", null);

    public Task<GuardianStartResponse?> StartTenantUpgradeViaGuardianAsync(bool rebuild = true) =>
        StartGuardianJobAsync($"/api/upgrade/tenant?rebuild={rebuild.ToString().ToLower()}", null);

    /// <summary>
    /// Nowa wersja dla trenerów w JEDNYM zadaniu Guardiana: budowa obrazu i od razu wdrożenie
    /// na aktywne instancje. Wcześniej Portal wysyłał drugie polecenie po zakończeniu budowy
    /// i trafiał na moment, gdy Guardian jeszcze trzymał blokadę — stąd „nie odpowiedział”.
    /// </summary>
    public async Task<GuardianStartResponse?> StartTenantReleaseViaGuardianAsync(int concurrency = 3, bool stopOnFirstFailure = false)
    {
        var body = await BuildRolloutAsync(concurrency, stopOnFirstFailure, null);
        if (body is null) return await StartTenantUpgradeViaGuardianAsync(true); // brak aktywnych — sam obraz
        return await StartGuardianJobAsync("/api/upgrade/tenant?rebuild=true", body);
    }

    /// <summary>Lista instancji do wdrożenia + adres, pod którym Guardian ma je sprawdzać (ten sam co Portal).</summary>
    private async Task<object?> BuildRolloutAsync(int concurrency, bool stopOnFirstFailure, IReadOnlyCollection<string>? onlySlugs)
    {
        await using var db = dbFactory.CreateDbContext();
        var q = db.Tenants.AsNoTracking().Where(t => t.Status == Entities.TenantStatus.Active);
        if (onlySlugs is { Count: > 0 }) q = q.Where(t => onlySlugs.Contains(t.Slug));
        var tenants = await q.Select(t => new { slug = t.Slug, port = t.Port }).ToListAsync();
        if (tenants.Count == 0) return null;
        return new
        {
            tenants,
            concurrency,
            stopOnFirstFailure,
            healthHost = config.GetValue<string>("Portal:ForwardHost") ?? "192.168.0.220"
        };
    }

    /// <summary>
    /// Start zadania w Guardianie. Zwraca prawdziwy powód odmowy (np. „trwa inne zadanie”)
    /// zamiast null, a przy chwilowym „w toku” ponawia przez ok. 30 s.
    /// </summary>
    private async Task<GuardianStartResponse?> StartGuardianJobAsync(string path, object? body)
    {
        var (url, secret) = await GetGuardianConfigAsync();
        for (var attempt = 1; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{url}{path}");
            req.Headers.Add("X-Guardian-Secret", secret);
            if (body is not null)
                req.Content = new StringContent(JsonSerializer.Serialize(body, _jsonOpts), System.Text.Encoding.UTF8, "application/json");
            try
            {
                using var resp = await _guardianHttp.SendAsync(req);
                var json = await resp.Content.ReadAsStringAsync();
                GuardianStartResponse? parsed = null;
                try { parsed = string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<GuardianStartResponse>(json, _jsonOpts); }
                catch (JsonException) { /* odpowiedź nie-JSON (np. 401 „Unauthorized”) */ }

                if (resp.IsSuccessStatusCode) return parsed;
                if (resp.StatusCode == System.Net.HttpStatusCode.Conflict && attempt < 4)
                {
                    await Task.Delay(TimeSpan.FromSeconds(8));
                    continue;
                }
                var reason = parsed?.Error ?? resp.StatusCode switch
                {
                    System.Net.HttpStatusCode.Unauthorized => "Guardian odrzucił sekret — sprawdź GUARDIAN_SECRET w Portalu i Guardianie.",
                    System.Net.HttpStatusCode.ServiceUnavailable => "Guardian nie ma ustawionego sekretu (GUARDIAN_SECRET).",
                    _ => $"Guardian odpowiedział HTTP {(int)resp.StatusCode}."
                };
                logger.LogWarning("Guardian odmówił startu {Path}: {Reason}", path, reason);
                return new GuardianStartResponse(false, null, reason);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Guardian nieosiągalny: {Path}", path);
                return new GuardianStartResponse(false, null, $"Nie mogę połączyć się z Guardianem ({url}): {ex.Message}");
            }
        }
    }

    public async Task<GuardianJobDto?> GetGuardianJobAsync(string jobId)
    {
        var json = await CallGuardianAsync(HttpMethod.Get, $"/api/upgrade/jobs/{jobId}");
        if (json is null) return null;
        return JsonSerializer.Deserialize<GuardianJobDto>(json, _jsonOpts);
    }

    public async Task<GuardianActiveResponse?> GetGuardianActiveJobAsync()
    {
        var json = await CallGuardianAsync(HttpMethod.Get, "/api/upgrade/active");
        if (json is null) return null;
        return JsonSerializer.Deserialize<GuardianActiveResponse>(json, _jsonOpts);
    }

    public async Task<List<GuardianJobDto>> GetGuardianHistoryAsync(int limit = 10)
    {
        var json = await CallGuardianAsync(HttpMethod.Get, $"/api/upgrade/history?limit={limit}");
        if (json is null) return [];
        return JsonSerializer.Deserialize<List<GuardianJobDto>>(json, _jsonOpts) ?? [];
    }

    /// <summary>Renderer Studia reklam: Guardian buduje obraz ze studio/ i podmienia kontener (pierwszy raz — zakłada go).</summary>
    public Task<GuardianStartResponse?> StartRendererUpgradeViaGuardianAsync() =>
        StartGuardianJobAsync("/api/upgrade/renderer", null);

    /// <summary>Stan renderera; null, gdy Guardian nie odpowiada albo jest w starszej wersji (bez renderera).</summary>
    public async Task<RendererStatusDto?> GetRendererStatusAsync()
    {
        var json = await CallGuardianAsync(HttpMethod.Get, "/api/renderer");
        if (json is null) return null;
        try { return JsonSerializer.Deserialize<RendererStatusDto>(json, _jsonOpts); }
        catch (JsonException) { return null; }
    }

    public Task<GuardianStartResponse?> RollbackPortalViaGuardianAsync() =>
        StartGuardianJobAsync("/api/rollback/portal", null);

    /// <summary>Wdrożenie gotowego obrazu na aktywne instancje (albo tylko wskazane — np. jedną z karty trenera).</summary>
    public async Task<GuardianStartResponse?> StartTenantRollingUpdateViaGuardianAsync(
        int concurrency = 3, bool stopOnFirstFailure = false, IReadOnlyCollection<string>? onlySlugs = null)
    {
        var body = await BuildRolloutAsync(concurrency, stopOnFirstFailure, onlySlugs);
        if (body is null) return new GuardianStartResponse(false, null, "Brak aktywnych tenantów.");
        return await StartGuardianJobAsync("/api/upgrade/tenants/rolling", body);
    }

    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };
}

public record GuardianStartResponse(bool Started, string? JobId, string? Error);

/// <summary>Stan renderera Studia reklam według Guardiana (kontener hantly-renderer).</summary>
public record RendererStatusDto(bool Exists, bool Running, string? Image, string? StartedAt, RendererHealthDto? Health);

/// <summary>/health renderera: wersja i bieżąca praca (busy = render, zrzuty, post…).</summary>
public record RendererHealthDto(bool Ok, string? Commit, string? Busy, int Queued, int Voicing, int Progress);
public record GuardianActiveResponse(bool Active, GuardianJobDto? Job);

public class GuardianStatusDto
{
    public bool Healthy { get; set; }
    public string Uptime { get; set; } = "";
    public bool PortalHealthy { get; set; }
    public DateTime? PortalLastChecked { get; set; }
    public GuardianJobDto? ActiveJob { get; set; }
    public int TotalJobs { get; set; }
}

public class GuardianJobDto
{
    public string Id { get; set; } = "";
    public string Target { get; set; } = "";
    public string Stage { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTime StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string CommitBefore { get; set; } = "";
    public string CommitAfter { get; set; } = "";
    public string? Error { get; set; }
    public List<GuardianLogEntryDto> Log { get; set; } = [];
    public List<GuardianTenantResultDto>? TenantResults { get; set; }
    public int TenantsTotal { get; set; }
    public int TenantsCompleted { get; set; }
    public int Concurrency { get; set; }
}

public class GuardianTenantResultDto
{
    public string Slug { get; set; } = "";
    public string Status { get; set; } = "";
    public string? Error { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}

public class GuardianLogEntryDto
{
    public DateTime Timestamp { get; set; }
    public string Stage { get; set; } = "";
    public string Message { get; set; } = "";
    public string Level { get; set; } = "info";
}

public class VersionInfo
{
    public string Commit { get; set; } = "unknown";
    public string BuildTime { get; set; } = "unknown";
    public string Branch { get; set; } = "master";
    public string Message { get; set; } = "";
    public string CommitShort => Commit.Length > 7 ? Commit[..7] : Commit;
}

public class RemoteInfo
{
    public string Commit { get; set; } = "";
    public string Message { get; set; } = "";
    public string Author { get; set; } = "";
    public string Date { get; set; } = "";
    public string CommitShort => Commit.Length > 7 ? Commit[..7] : Commit;
}

public record UpgradeResult(bool Success, string Summary, List<string> Log);
