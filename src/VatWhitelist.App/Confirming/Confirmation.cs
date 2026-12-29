namespace VatWhitelist.App.Confirming;

/// <summary>The answer of the Ministry's API about one payment.</summary>
/// <param name="IsAssigned">Whether the account belongs to an active VAT taxpayer with this NIP, or <c>null</c> when there is no answer.</param>
/// <param name="RequestId">The identifier that can prove to the tax office that the question was asked.</param>
/// <param name="AnsweredAt">The time of the answer, exactly as the Ministry gives it.</param>
/// <param name="Problem">Why there is no answer, in Polish, for the user.</param>
public sealed record Confirmation(bool? IsAssigned, string? RequestId, string? AnsweredAt, string? Problem)
{
    public static Confirmation Missing(string problem) => new(null, null, null, problem);
}
