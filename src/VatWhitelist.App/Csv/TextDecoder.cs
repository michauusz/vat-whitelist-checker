using System.Text;

namespace VatWhitelist.App.Csv;

/// <summary>Finds out how the text of a file is encoded.</summary>
internal static class TextDecoder
{
    private const int Windows1250 = 1250;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <exception cref="InputException">The file is an Excel workbook.</exception>
    public static string Decode(ReadOnlySpan<byte> file)
    {
        if (file.StartsWith("PK\u0003\u0004"u8) || file.StartsWith((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0]))
        {
            throw new InputException("To jest plik Excela. Otwórz go i zapisz jako „CSV UTF-8 (rozdzielany przecinkami)”.");
        }

        if (file.StartsWith(Encoding.UTF8.Preamble))
        {
            return Encoding.UTF8.GetString(file[Encoding.UTF8.Preamble.Length..]);
        }

        if (file.StartsWith(Encoding.BigEndianUnicode.Preamble))
        {
            return Encoding.BigEndianUnicode.GetString(file[Encoding.BigEndianUnicode.Preamble.Length..]);
        }

        if (file.StartsWith(Encoding.Unicode.Preamble))
        {
            return Encoding.Unicode.GetString(file[Encoding.Unicode.Preamble.Length..]);
        }

        try
        {
            return StrictUtf8.GetString(file);
        }
        catch (DecoderFallbackException)
        {
            // The ordinary "CSV" format of Polish Excel. Polish letters written this way are never valid UTF-8 in practice.
            return CodePagesEncodingProvider.Instance.GetEncoding(Windows1250)!.GetString(file);
        }
    }
}
