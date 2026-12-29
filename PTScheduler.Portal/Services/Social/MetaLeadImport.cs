using System.Text.Json;
using PTScheduler.Portal.Services.Marketing;

namespace PTScheduler.Portal.Services.Social;

/// <summary>
/// Pobieranie adresów z formularza Meta — sama logika kolejki (bez bazy i sieci), żeby jeden zły adres nie blokował następnych:
/// nieudany mail trafia na listę ponowień i idziemy dalej; dopiero kilka błędów z rzędu to awaria poczty i przerwa do następnego przebiegu.
/// Pamiętamy tylko identyfikatory zgłoszeń w Meta — nigdy adresu.
/// </summary>
public static class MetaLeadImport
{
    public sealed record Retry(string Id, int Tries, DateTime NextAt);

    /// <summary>Stan pobierania jednej promocji (JSON w <see cref="Entities.AdPromotion.LeadStateJson"/>).</summary>
    public sealed class State
    {
        /// <summary>Ostatnio obsłużone zgłoszenia — okna pobierania nachodzą na siebie, więc te pomijamy.</summary>
        public List<string> Recent { get; set; } = [];
        public List<Retry> Retries { get; set; } = [];
        /// <summary>Adresy, na które mail nie dotrze: odrzucone, błędne albo po wyczerpaniu prób.</summary>
        public int Lost { get; set; }
        /// <summary>Formularz pyta „Kogo trenujesz?” — wtedy liczymy trenerów, a nie wszystkie adresy.</summary>
        public bool AsksRole { get; set; }
        /// <summary>Doręczone zgłoszenia według odpowiedzi (klucze <see cref="LeadRole"/>, „?” — bez odpowiedzi). Same liczby, bez powiązania z adresem.</summary>
        public Dictionary<string, int> Roles { get; set; } = [];
        /// <summary>Doręczone zgłoszenia i sami trenerzy według grupy odbiorców (id zestawu w Meta).</summary>
        public Dictionary<string, int> SetLeads { get; set; } = [];
        public Dictionary<string, int> SetTrainers { get; set; } = [];

        public int Answers() => Roles.Values.Sum();
        public int Trainers() => Answers() - Roles.GetValueOrDefault(LeadRole.None);
        /// <summary>Trenerzy z jednej grupy; null — Meta nie podała grupy przy każdym zgłoszeniu, więc podział byłby zgadywaniem.</summary>
        public int? TrainersOf(string? adSetId) =>
            AsksRole && adSetId is not null && Answers() > 0 && SetLeads.Values.Sum() == Answers() ? SetTrainers.GetValueOrDefault(adSetId) : null;

        public void Count(AdsClient.Lead lead)
        {
            if (!AsksRole) return;
            var role = lead.Role ?? "?";
            Roles[role] = Roles.GetValueOrDefault(role) + 1;
            if (lead.AdSetId is not { Length: > 0 } set) return;
            SetLeads[set] = SetLeads.GetValueOrDefault(set) + 1;
            if (LeadRole.IsTrainer(lead.Role)) SetTrainers[set] = SetTrainers.GetValueOrDefault(set) + 1;
        }

        public static State Parse(string? json)
        {
            try { return string.IsNullOrWhiteSpace(json) ? new() : JsonSerializer.Deserialize<State>(json) ?? new(); }
            catch (JsonException) { return new(); }
        }

        public string ToJson() => JsonSerializer.Serialize(this);
    }

    /// <summary>Okno zachodzi 10 minut wstecz: zgłoszenia z tej samej sekundy i te, które Meta pokaże z opóźnieniem.</summary>
    public static readonly TimeSpan Overlap = TimeSpan.FromMinutes(10);
    /// <summary>Przerwy między próbami jednego adresu (razem ok. 2,7 dnia) — potem odpuszczamy.</summary>
    public static readonly TimeSpan[] Backoff =
        [TimeSpan.FromMinutes(20), TimeSpan.FromHours(1), TimeSpan.FromHours(4), TimeSpan.FromHours(12), TimeSpan.FromHours(24), TimeSpan.FromHours(24)];
    /// <summary>Tyle błędów z rzędu to awaria poczty, a nie złe adresy.</summary>
    public const int OutageAfter = 3;
    public const int RecentKept = 500;

    /// <param name="Delivered">Ile adresów dostało link do demo.</param>
    /// <param name="Outage">Poczta nie działa — resztę obsłuży następny przebieg.</param>
    public sealed record Outcome(int Delivered, bool Outage);

    /// <param name="since">Do kiedy już pobraliśmy (znacznik postępu).</param>
    /// <param name="fetch">Zgłoszenia od podanej chwili, najstarsze pierwsze.</param>
    /// <param name="one">Jedno zgłoszenie po id (ponowienie); null — Meta go teraz nie oddała.</param>
    /// <param name="deliver">Mail z linkiem do demo i ewentualny zapis do serii.</param>
    /// <param name="save">Zapis po każdym zgłoszeniu: (nowy znacznik albo null, czy mail doszedł).</param>
    public static async Task<Outcome> RunAsync(State state, DateTime since, DateTime now,
        Func<DateTime, Task<List<AdsClient.Lead>>> fetch, Func<string, Task<AdsClient.Lead?>> one,
        Func<AdsClient.Lead, Task<LeadService.CaptureResult>> deliver, Func<DateTime?, bool, Task> save)
    {
        int delivered = 0, failedInRow = 0;

        void Postpone(string id, int tries)
        {
            state.Retries.RemoveAll(x => x.Id == id);
            if (tries < Backoff.Length) state.Retries.Add(new(id, tries + 1, now + Backoff[tries]));
            else state.Lost++;
        }

        // Zwraca false, gdy trzeba przerwać (awaria poczty).
        async Task<bool> HandleAsync(AdsClient.Lead lead, int tries, DateTime? watermark)
        {
            var r = string.IsNullOrWhiteSpace(lead.Email) ? LeadService.CaptureResult.Invalid : await deliver(lead);
            var ok = r is LeadService.CaptureResult.Sent or LeadService.CaptureResult.Joined;
            if (r == LeadService.CaptureResult.Failed)
            {
                failedInRow++;
                Postpone(lead.Id, tries);
            }
            else if (r == LeadService.CaptureResult.Rejected)
            {
                // Zwykle literówka, ale „odrzucony” bywa też każdy adres, gdy kłopot ma nasze konto pocztowe — jedna próba po dobie, seria przerywa.
                failedInRow++;
                state.Retries.RemoveAll(x => x.Id == lead.Id);
                if (tries == 0) state.Retries.Add(new(lead.Id, Backoff.Length, now + TimeSpan.FromHours(24)));
                else state.Lost++;
            }
            else
            {
                failedInRow = 0;
                state.Retries.RemoveAll(x => x.Id == lead.Id);
                if (ok) { delivered++; state.Count(lead); }
                else state.Lost++;
            }
            await save(watermark, ok);
            return failedInRow < OutageAfter;
        }

        foreach (var retry in state.Retries.Where(x => x.NextAt <= now).OrderBy(x => x.NextAt).ToList())
        {
            if (await one(retry.Id) is not { } lead)
            {
                // Meta nie oddała zgłoszenia (usunięte albo chwilowy błąd) — to też próba, ale nie zatrzymuje pozostałych.
                Postpone(retry.Id, retry.Tries);
                await save(null, false);
                continue;
            }
            if (!await HandleAsync(lead, retry.Tries, null)) return new(delivered, true);
        }

        var top = since;
        foreach (var lead in (await fetch(since - Overlap)).OrderBy(l => l.CreatedUtc))
        {
            if (lead.Id.Length == 0 || state.Recent.Contains(lead.Id)) continue;
            state.Recent.Add(lead.Id);
            if (state.Recent.Count > RecentKept) state.Recent.RemoveRange(0, state.Recent.Count - RecentKept);
            if (lead.CreatedUtc > top) top = lead.CreatedUtc;
            if (!await HandleAsync(lead, 0, top)) return new(delivered, true);
        }
        return new(delivered, false);
    }
}
