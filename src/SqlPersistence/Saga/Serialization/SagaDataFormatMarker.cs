using System;
using System.Globalization;

enum SagaDataFormatMarkerOutcome
{
    NoMarker,
    Stale,
    SystemTextJson,
    UnknownFormat,
    Malformed
}

// The marker is "<format-name>:<stamp>" and is valid only while the stamp equals the row's Concurrency, because every writer that does not know the marker bumps Concurrency without touching Metadata.
static class SagaDataFormatMarker
{
    const string SystemTextJsonName = "SystemTextJson";

    public static string Create(SagaDataFormat format, int concurrency)
    {
        if (format != SagaDataFormat.SystemTextJson)
        {
            throw new ArgumentOutOfRangeException(nameof(format), format, "Only rows stored with System.Text.Json have a data format marker.");
        }
        ArgumentOutOfRangeException.ThrowIfNegative(concurrency);

        return string.Create(CultureInfo.InvariantCulture, $"{SystemTextJsonName}:{concurrency}");
    }

    public static SagaDataFormatMarkerOutcome Evaluate(string marker, int concurrency, out string formatName)
    {
        formatName = null;
        if (marker == null)
        {
            return SagaDataFormatMarkerOutcome.NoMarker;
        }

        var separator = marker.IndexOf(':');
        if (separator <= 0
            || !IsFormatName(marker.AsSpan(0, separator))
            || !int.TryParse(marker.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var stamp))
        {
            return SagaDataFormatMarkerOutcome.Malformed;
        }

        formatName = marker[..separator];
        if (stamp != concurrency)
        {
            return SagaDataFormatMarkerOutcome.Stale;
        }

        return formatName == SystemTextJsonName ? SagaDataFormatMarkerOutcome.SystemTextJson : SagaDataFormatMarkerOutcome.UnknownFormat;
    }

    static bool IsFormatName(ReadOnlySpan<char> name)
    {
        foreach (var character in name)
        {
            if (!char.IsAsciiLetterOrDigit(character))
            {
                return false;
            }
        }
        return true;
    }
}
