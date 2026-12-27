using System.Globalization;
using System.Text;
using System.Text.Json;
using VatWhitelist.Core;

namespace VatWhitelist.FlatFile;

/// <summary>Reads the JSON file published by the Ministry of Finance.</summary>
/// <remarks>
/// The file has about 500 MB, so it is read as a stream, in small blocks. Loading it into a document would take gigabytes.
/// </remarks>
public static class FlatFileReader
{
    private const int BufferSize = 64 * 1024;

    /// <summary>Reads the stream to its end.</summary>
    /// <exception cref="InvalidDataException">
    /// The content is not what the specification describes. A list read only in part would report listed accounts as missing,
    /// so nothing is skipped.
    /// </exception>
    public static WhitelistSnapshot Read(Stream json, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(json);

        try
        {
            return ReadContent(json, cancellationToken).ToSnapshot();
        }
        catch (Exception e) when (e is JsonException or FormatException)
        {
            throw new InvalidDataException($"The flat file has an unexpected format. {e.Message}", e);
        }
    }

    private static Content ReadContent(Stream json, CancellationToken cancellationToken)
    {
        var content = new Content();
        var buffer = new byte[BufferSize];
        var buffered = 0;
        var state = new JsonReaderState();
        var isFinalBlock = false;

        while (!isFinalBlock)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var read = json.Read(buffer, buffered, buffer.Length - buffered);
            isFinalBlock = read == 0;
            buffered += read;

            var reader = new Utf8JsonReader(buffer.AsSpan(0, buffered), isFinalBlock, state);
            while (reader.Read())
            {
                content.Add(ref reader);
            }

            // A value cut by the end of the block is moved to the front and completed by the next one.
            state = reader.CurrentState;
            var consumed = (int)reader.BytesConsumed;
            buffer.AsSpan(consumed, buffered - consumed).CopyTo(buffer);
            buffered -= consumed;
        }

        return content;
    }

    private sealed class Content
    {
        private const string HeaderSection = "naglowek";
        private const string ActiveSection = "skrotyPodatnikowCzynnych";
        private const string ExemptSection = "skrotyPodatnikowZwolnionych";
        private const string MaskSection = "maski";

        private readonly List<UInt128> _active = [];
        private readonly List<UInt128> _exempt = [];
        private readonly List<VirtualAccountMask> _masks = [];

        private string? _section;
        private string? _property;
        private string? _date;
        private string? _hashRounds;

        public void Add(ref Utf8JsonReader reader)
        {
            if (reader.TokenType == JsonTokenType.PropertyName)
            {
                _property = reader.GetString()!;
                if (reader.CurrentDepth == 1)
                {
                    _section = _property;
                }

                return;
            }

            switch (_section)
            {
                case ActiveSection or ExemptSection or MaskSection:
                    AddListToken(ref reader);
                    break;
                case HeaderSection when reader.TokenType is JsonTokenType.String or JsonTokenType.Number:
                    AddHeaderValue(ref reader);
                    break;
            }
        }

        public WhitelistSnapshot ToSnapshot()
        {
            // A renamed section looks like an empty one, and every account in it would look like a missing one.
            ThrowIfEmpty(_active.Count, ActiveSection);
            ThrowIfEmpty(_exempt.Count, ExemptSection);
            ThrowIfEmpty(_masks.Count, MaskSection);

            if (!DateOnly.TryParseExact(_date, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                throw new FormatException($"The date in the header is '{_date}'.");
            }

            if (!int.TryParse(_hashRounds, NumberStyles.None, CultureInfo.InvariantCulture, out var rounds) || rounds == 0)
            {
                throw new FormatException($"The number of hash rounds in the header is '{_hashRounds}'.");
            }

            return new WhitelistSnapshot(date, rounds, _active, _exempt, _masks);
        }

        private static void ThrowIfEmpty(int count, string section)
        {
            if (count == 0)
            {
                throw new FormatException($"The section '{section}' is missing or empty.");
            }
        }

        /// <summary>Accepts a plain list of texts and nothing else, so that no entry can be skipped without notice.</summary>
        private void AddListToken(ref Utf8JsonReader reader)
        {
            switch (reader.TokenType, reader.CurrentDepth)
            {
                case (JsonTokenType.StartArray, 1):
                    break;
                case (JsonTokenType.EndArray, 1):
                    _section = null;
                    break;
                case (JsonTokenType.String, 2):
                    AddEntry(ref reader);
                    break;
                default:
                    throw new FormatException($"The section '{_section}' is not a list of texts.");
            }
        }

        private void AddEntry(ref Utf8JsonReader reader)
        {
            switch (_section)
            {
                case ActiveSection:
                    _active.Add(FlatFileHash.Parse(reader.ValueSpan));
                    break;
                case ExemptSection:
                    _exempt.Add(FlatFileHash.Parse(reader.ValueSpan));
                    break;
                case MaskSection:
                    _masks.Add(VirtualAccountMask.Parse(reader.GetString()!));
                    break;
            }
        }

        private void AddHeaderValue(ref Utf8JsonReader reader)
        {
            // The same for "5000" and 5000, because only an example says which one it is.
            var value = Encoding.UTF8.GetString(reader.ValueSpan);
            switch (_property)
            {
                case "dataGenerowaniaDanych":
                    _date = value;
                    break;
                case "liczbaTransformacji":
                    _hashRounds = value;
                    break;
            }
        }
    }
}
