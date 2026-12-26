using System.Text.Json;
using FluentAssertions;
using PTScheduler.Portal.Services;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Pobieranie z Fakturowni: sprzedaż spoza Hantly do ewidencji bez dublowania, koszty, powiadomienia o limicie.</summary>
public class FakturowniaImportTests
{
    private static readonly (int? TenantId, decimal Amount, DateOnly Date)[] Payments =
        [(7, 99m, new DateOnly(2027, 1, 10)), (8, 199m, new DateOnly(2027, 2, 1))];

    [Fact]
    public void Invoice_for_a_trainer_payment_already_in_ledger_is_not_counted_twice()
    {
        FinanceRules.IsPlatformDuplicate(99m, new DateOnly(2027, 1, 12), 7, Payments).Should().BeTrue();
        FinanceRules.IsPlatformDuplicate(99m, new DateOnly(2027, 3, 30), 7, Payments).Should().BeFalse(); // inny miesiąc
        FinanceRules.IsPlatformDuplicate(150m, new DateOnly(2027, 1, 12), 7, Payments).Should().BeFalse(); // inna kwota
        FinanceRules.IsPlatformDuplicate(99m, new DateOnly(2027, 1, 12), null, Payments).Should().BeFalse(); // nabywca spoza Hantly
    }

    [Theory]
    [InlineData("Hostinger International", "VPS KVM 2", "serwer")]
    [InlineData("OVH", "Odnowienie domeny hantly.pl", "domeny")]
    [InlineData("Biuro Rachunkowe Kowalska", "Usługa księgowa", "księgowość")]
    [InlineData("Meta Platforms Ireland", "Reklama", "marketing")]
    [InlineData("OpenRouter", "Credits", "oprogramowanie")]
    [InlineData("Sklep ABC", "Długopisy", "inne")]
    public void Expense_category_is_guessed(string vendor, string what, string expected) =>
        FinanceRules.GuessExpenseCategory(vendor, what).Should().Be(expected);

    [Theory]
    [InlineData(1000, 11137.5, 1200, false, 0)]
    [InlineData(5000, 11137.5, 12000, false, 60)]  // w tym tempie limit pęknie
    [InlineData(9000, 11137.5, 9500, false, 80)]
    [InlineData(10100, 11137.5, 10500, false, 90)]
    [InlineData(11200, 11137.5, 11200, false, 100)]
    [InlineData(9000, 11137.5, 9000, true, 100)]
    public void Alert_level(decimal total, decimal limit, decimal forecast, bool exceeded, int expected) =>
        FinanceRules.AlertLevel(total, limit, forecast, exceeded).Should().Be(expected);

    [Fact]
    public void Exceeded_alert_goes_out_after_the_80_percent_one()
    {
        // Wcześniej porównanie tekstowe „…-100” < „…-80” blokowało e-mail o przekroczeniu.
        FinanceRules.ShouldAlert("2027-Q1-80", 2027, 1, 100).Should().BeTrue();
        FinanceRules.ShouldAlert("2027-Q1-80", 2027, 1, 90).Should().BeTrue();
        FinanceRules.ShouldAlert("2027-Q1-90", 2027, 1, 80).Should().BeFalse();
        FinanceRules.ShouldAlert("2027-Q1-100", 2027, 1, 100).Should().BeFalse();
        FinanceRules.ShouldAlert("2026-Q4-100", 2027, 1, 60).Should().BeTrue(); // nowy kwartał
        FinanceRules.ShouldAlert(null, 2027, 1, 0).Should().BeFalse();
    }

    [Fact]
    public void Expense_from_fakturownia_is_recognised_and_parsed()
    {
        var json = JsonDocument.Parse("""
            [{"id": 501, "number": "FV/12/2027", "kind": "vat", "income": false, "issue_date": "2027-01-05", "sell_date": "2027-01-04",
              "seller_name": "Hostinger International Ltd", "seller_tax_no": "LT100011111", "buyer_name": "Patryk",
              "price_gross": "59.99", "price_net": "59.99", "currency": "PLN",
              "positions": [{"name": "VPS KVM 2", "quantity": "1", "total_price_gross": "59.99", "total_price_net": "59.99", "tax": "np"}]},
             {"id": 502, "number": "R/1/2027", "kind": "bill", "income": true, "issue_date": "2027-01-06", "buyer_name": "Klient", "price_gross": "100"}]
            """).RootElement;
        var expense = json[0];
        FakturowniaClient.IsExpense(expense).Should().BeTrue();
        FakturowniaClient.IsExpense(json[1]).Should().BeFalse();

        var x = FakturowniaClient.ParseExpense(expense)!;
        x.Id.Should().Be("501");
        x.Date.Should().Be(new DateOnly(2027, 1, 5));
        x.Vendor.Should().Be("Hostinger International Ltd");
        x.Gross.Should().Be(59.99m);
        x.Description.Should().Be("VPS KVM 2");
        FinanceRules.GuessExpenseCategory(x.Vendor, x.Description).Should().Be("serwer");
    }
}
