namespace VatWhitelist.App.Csv;

/// <param name="Number">The number of the column, counted from 1.</param>
/// <param name="Name">The name from the file, or the first value when the file has no names.</param>
public sealed record ColumnName(int Number, string Name);

/// <summary>The program does not know which column to check, so the user has to choose.</summary>
/// <param name="question">What is not clear, in Polish.</param>
/// <param name="columns">All columns of the file.</param>
/// <param name="exampleNip">A possible answer when the column with NIPs has to be chosen, otherwise <c>null</c>.</param>
/// <param name="exampleAccount">The same for the bank account.</param>
public sealed class ColumnChoiceException(string question, IReadOnlyList<ColumnName> columns, int? exampleNip, int? exampleAccount)
    : InputException(question)
{
    public IReadOnlyList<ColumnName> Columns { get; } = columns;

    public int? ExampleNip { get; } = exampleNip;

    public int? ExampleAccount { get; } = exampleAccount;
}
