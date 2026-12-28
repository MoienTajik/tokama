using System.Globalization;

namespace Tokama.Shared.Text;

/// <summary>What something cost, as a sentence says it.</summary>
public static class Dollars
{
    /// <summary>"$0.21", or "less than $0.01".</summary>
    public static string Cents(decimal amount) =>
        amount < 0.005m ? "less than $0.01" : "$" + amount.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>"about $0.21", or "less than $0.01": an amount too small to show is not "about" anything.</summary>
    public static string AboutCents(decimal amount) => amount < 0.005m ? Cents(amount) : "about " + Cents(amount);
}
