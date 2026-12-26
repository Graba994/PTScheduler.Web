using FluentAssertions;
using PTScheduler.Application.Finance;
using Xunit;

namespace PTScheduler.Tests;

public class FinancePeriodTests
{
    private static readonly DateTime Today = new(2026, 12, 9);

    [Fact]
    public void Last_months_include_the_current_month()
    {
        var p = FinancePeriod.LastMonths(6, Today);
        p.From.Should().Be(new DateTime(2026, 7, 1));
        p.To.Should().Be(new DateTime(2027, 1, 1));
        p.Months.Should().Be(6);
        p.Label.Should().Be("lip – gru 2026");
        p.Length.Should().Be("6 miesięcy");
        FinancePeriod.LastMonths(24, Today).Label.Should().Be("sty 2025 – gru 2026");
    }

    [Fact]
    public void Month_quarter_year_and_range()
    {
        FinancePeriod.Month(2026, 11).Label.Should().Be("listopad 2026");
        FinancePeriod.Month(2026, 11).IsSingleMonth.Should().BeTrue();
        FinancePeriod.Quarter(2026, 3).Should().Be(new FinancePeriod(new DateTime(2026, 7, 1), new DateTime(2026, 10, 1), "quarter"));
        FinancePeriod.Quarter(2026, 3).Label.Should().Be("III kw. 2026");
        FinancePeriod.Year(2025).Months.Should().Be(12);
        var r = FinancePeriod.Range(new DateTime(2026, 5, 1), new DateTime(2026, 2, 1));
        (r.From, r.To, r.Months, r.Length).Should().Be((new DateTime(2026, 2, 1), new DateTime(2026, 6, 1), 4, "4 miesiące"));
        FinancePeriod.Range(new DateTime(2026, 5, 1), new DateTime(2026, 5, 1)).Kind.Should().Be("month");
        FinancePeriod.LastMonths(22, Today).Length.Should().Be("22 miesiące");
        FinancePeriod.LastMonths(12, Today).Length.Should().Be("12 miesięcy");
        FinancePeriod.LastMonths(1, Today).Length.Should().Be("1 miesiąc");
    }

    [Fact]
    public void Shift_moves_by_its_own_length_and_contains_checks_bounds()
    {
        FinancePeriod.Month(2026, 1).Shift(-1).Should().Be(FinancePeriod.Month(2025, 12));
        FinancePeriod.Quarter(2026, 1).Shift(1).Should().Be(FinancePeriod.Quarter(2026, 2));
        var last = FinancePeriod.LastMonths(3, Today).Shift(-1);
        (last.From, last.To, last.Kind).Should().Be((new DateTime(2026, 7, 1), new DateTime(2026, 10, 1), "range"));
        var nov = FinancePeriod.Month(2026, 11);
        nov.Contains(new DateTime(2026, 11, 30, 23, 59, 0)).Should().BeTrue();
        nov.Contains(new DateTime(2026, 12, 1)).Should().BeFalse();
        nov.ReachesToday(Today).Should().BeFalse();
        FinancePeriod.Month(2026, 12).ReachesToday(Today).Should().BeTrue();
        nov.MonthStarts().Should().ContainSingle();
    }

    [Theory]
    [InlineData("2026-11", "month", 1)]
    [InlineData("2026-q4", "quarter", 3)]
    [InlineData("2025", "year", 12)]
    [InlineData("6m", "last", 6)]
    [InlineData("2026-02..2026-05", "range", 4)]
    public void Query_round_trips(string query, string kind, int months)
    {
        var p = FinancePeriod.FromQuery(query, Today)!;
        p.Kind.Should().Be(kind);
        p.Months.Should().Be(months);
        p.ToQuery().Should().Be(query);
        FinancePeriod.FromQuery(p.ToQuery(), Today).Should().Be(p);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("jutro")]
    [InlineData("1999-01")]
    [InlineData("500m")]
    [InlineData("2026-13")]
    public void Bad_query_is_ignored(string? query) => FinancePeriod.FromQuery(query, Today).Should().BeNull();
}
