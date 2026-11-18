using Ocs.Core;

namespace Ocs.Tests;

public class CurrencyTests
{
    const string EconomyData = """
          currency_code[]: "EUR"
          currency_ratio[]: 1
          currency_sign1[]: ""
          currency_sign2[]: "€"
          currency_sign3[]: ""
          currency_code[]: "PLN"
          currency_ratio[]: 4.3778
          currency_sign1[]: ""
          currency_sign2[]: ""
          currency_sign3[]: " zł"
          currency_code[]: "RUB"
          currency_ratio[]: 95.44
          currency_sign1[]: ""
          currency_sign2[]: "₽"
          currency_sign3[]: ""
          currency_code[]: "BGN*"
          currency_ratio[]: 1.9558
          currency_sign1[]: ""
          currency_sign2[]: "лв"
          currency_sign3[]: ""
        """;

    [Fact]
    public void Parses_currencies_in_g_currency_order()
    {
        var list = Currency.Parse(EconomyData);
        Assert.Equal(["EUR", "PLN", "RUB", "BGN"], list.Select(c => c.Code));
        Assert.Equal(95.44, list[2].Ratio);
    }

    [Fact]
    public void Formats_euros_in_the_players_currency()
    {
        var list = Currency.Parse(EconomyData);
        Assert.Equal("25 603 €", list[0].Format(25603).Replace(' ', ' '));
        Assert.Equal("₽2 443 550", list[2].Format(25603).Replace(' ', ' '));
        Assert.Equal("+112 089 zł", list[1].Format(25604, signed: true).Replace(' ', ' '));
        Assert.Equal("−₽95 440", list[2].Format(-1000).Replace(' ', ' '));
    }

    [Fact]
    public void Reads_currency_and_language_from_profile_config()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ocs-cur-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "config.cfg"), "uset g_lang \"ru_ru\"\nuset g_currency \"9\"\n");
            Assert.Equal(new ProfileSettings(9, "ru_ru"), ProfileSettings.Read(dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}
