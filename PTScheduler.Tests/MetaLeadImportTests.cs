using FluentAssertions;
using PTScheduler.Portal.Services.Marketing;
using PTScheduler.Portal.Services.Social;
using Xunit;
using R = PTScheduler.Portal.Services.Marketing.LeadService.CaptureResult;

namespace PTScheduler.Tests;

/// <summary>Kolejka adresów z formularza Meta: zły adres nie blokuje następnych, nikt nie dostaje dwóch maili, awaria poczty nie gubi kontaktów.</summary>
public class MetaLeadImportTests
{
    private static readonly DateTime T0 = new(2027, 1, 4, 10, 0, 0, DateTimeKind.Utc);

    private sealed class Box
    {
        public MetaLeadImport.State State = new();
        public DateTime Since = T0;
        public List<AdsClient.Lead> Meta = [];
        public Func<string, R> Mail = _ => R.Sent;
        public List<string> Tried = [];
        public int Delivered;

        public Task<MetaLeadImport.Outcome> RunAsync(DateTime now) => MetaLeadImport.RunAsync(State, Since, now,
            since => Task.FromResult(Meta.Where(l => l.CreatedUtc > since).ToList()),
            id => Task.FromResult(Meta.FirstOrDefault(l => l.Id == id)),
            lead => { Tried.Add(lead.Id); return Task.FromResult(Mail(lead.Id)); },
            (watermark, ok) =>
            {
                if (watermark is { } at) Since = at;
                if (ok) Delivered++;
                return Task.CompletedTask;
            });

        public void Add(string id, int second, string? email = "x@y.pl") => Meta.Add(new(id, T0.AddSeconds(second), email, false));
    }

    [Fact]
    public async Task OneBadAddressDoesNotStopTheRest()
    {
        var b = new Box { Mail = id => id == "zly" ? R.Failed : R.Sent };
        b.Add("zly", 1); b.Add("a", 2); b.Add("b", 3);
        var r = await b.RunAsync(T0.AddMinutes(1));
        r.Should().Be(new MetaLeadImport.Outcome(2, false));
        b.Tried.Should().Equal("zly", "a", "b");
        b.State.Retries.Should().ContainSingle().Which.Id.Should().Be("zly");

        // Kolejne próby coraz rzadziej, aż odpuszczamy — a nowe adresy cały czas przechodzą.
        var now = T0.AddMinutes(1);
        for (var i = 0; i < 12; i++) { now = now.AddHours(25); await b.RunAsync(now); }
        b.State.Retries.Should().BeEmpty();
        b.State.Lost.Should().Be(1);
        b.Tried.Count(x => x == "zly").Should().Be(1 + MetaLeadImport.Backoff.Length);
        b.Add("c", 60 * 60 * 24 * 14);
        await b.RunAsync(now.AddDays(30));
        b.Delivered.Should().Be(3);
    }

    [Fact]
    public async Task NobodyGetsTheSameMailTwice()
    {
        var b = new Box();
        b.Add("a", 5); b.Add("b", 5); // ta sama sekunda
        await b.RunAsync(T0.AddMinutes(1));
        b.Add("spozniony", 4); // Meta pokazała z opóźnieniem zgłoszenie starsze niż znacznik postępu
        await b.RunAsync(T0.AddMinutes(20));
        await b.RunAsync(T0.AddMinutes(40));
        b.Tried.Should().Equal("a", "b", "spozniony");
    }

    [Fact]
    public async Task MailOutageStopsTheRunAndEveryoneIsServedLater()
    {
        var working = false;
        var b = new Box { Mail = _ => working ? R.Sent : R.Failed };
        for (var i = 0; i < 10; i++) b.Add($"l{i}", i + 1);
        (await b.RunAsync(T0.AddMinutes(1))).Outage.Should().BeTrue();
        b.Tried.Should().HaveCount(MetaLeadImport.OutageAfter, "przy awarii nie próbujemy wszystkich");
        b.State.Lost.Should().Be(0);

        working = true;
        (await b.RunAsync(T0.AddMinutes(30))).Outage.Should().BeFalse();
        b.Delivered.Should().Be(10);
        b.State.Retries.Should().BeEmpty();
    }

    [Fact]
    public async Task RejectedAddressGetsOneMoreTryAndEmptyNone()
    {
        var b = new Box { Mail = id => id == "odrzucony" ? R.Rejected : R.Joined };
        b.Add("odrzucony", 1); b.Add("bez-adresu", 2, null); b.Add("ok", 3);
        await b.RunAsync(T0.AddMinutes(1));
        await b.RunAsync(T0.AddMinutes(30));
        b.State.Lost.Should().Be(1, "na razie tylko zgłoszenie bez adresu");
        b.Tried.Should().Equal("odrzucony", "ok");
        await b.RunAsync(T0.AddHours(25));
        await b.RunAsync(T0.AddHours(60));
        b.State.Lost.Should().Be(2);
        b.State.Retries.Should().BeEmpty();
        b.Delivered.Should().Be(1);
        b.Tried.Should().Equal("odrzucony", "ok", "odrzucony");
    }

    [Fact]
    public async Task WhenEveryoneIsRejectedWeStopInsteadOfLosingContacts()
    {
        var b = new Box { Mail = _ => R.Rejected };
        for (var i = 0; i < 10; i++) b.Add($"l{i}", i + 1);
        (await b.RunAsync(T0.AddMinutes(1))).Outage.Should().BeTrue();
        b.State.Lost.Should().Be(0);
        b.Mail = _ => R.Sent;
        await b.RunAsync(T0.AddMinutes(30));
        await b.RunAsync(T0.AddHours(25));
        b.Delivered.Should().Be(10);
    }

    [Fact]
    public async Task LeadThatMetaWontReturnDoesNotBlockNewOnes()
    {
        var b = new Box { State = new() { Retries = [new("zniknal", 1, T0)] } };
        b.Add("nowy", 1);
        await b.RunAsync(T0.AddMinutes(1));
        b.Delivered.Should().Be(1);
        b.State.Retries.Should().ContainSingle().Which.Tries.Should().Be(2);
    }

    [Fact]
    public void StateHoldsOnlyIdsAndSurvivesBadJson()
    {
        MetaLeadImport.State.Parse(null).Recent.Should().BeEmpty();
        MetaLeadImport.State.Parse("{}").Lost.Should().Be(0);
        MetaLeadImport.State.Parse("popsute").Retries.Should().BeEmpty();
        var s = new MetaLeadImport.State { Recent = ["1"], Retries = [new("2", 1, T0)], Lost = 3 };
        var back = MetaLeadImport.State.Parse(s.ToJson());
        back.Recent.Should().Equal("1");
        back.Retries.Should().Equal(new MetaLeadImport.Retry("2", 1, T0));
        back.Lost.Should().Be(3);
    }
}
