using System;
using System.Globalization;

namespace FortTunnel.Guard;

internal static class CoreDurationParser
{
    public static readonly TimeSpan MaxDuration = TimeSpan.FromDays(30);

    public static bool TryParse(string? text, out TimeSpan duration)
    {
        duration = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string value = text.Trim();
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            value = value[1..^1].Trim();
        }
        if (value.Length == 0)
        {
            return false;
        }

        int index = 0;
        if (value[index] == '+')
        {
            index++;
        }
        else if (value[index] == '-')
        {
            return false;
        }

        if (index >= value.Length)
        {
            return false;
        }

        double totalSeconds = 0;
        bool parsedAny = false;
        while (index < value.Length)
        {
            int numberStart = index;
            bool sawDot = false;
            while (index < value.Length && (char.IsDigit(value[index]) || (!sawDot && value[index] == '.')))
            {
                if (value[index] == '.')
                {
                    sawDot = true;
                }
                index++;
            }
            if (index == numberStart)
            {
                return false;
            }

            string numberText = value[numberStart..index];
            if (!double.TryParse(numberText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number))
            {
                return false;
            }

            int unitStart = index;
            while (index < value.Length && !char.IsDigit(value[index]) && value[index] != '.')
            {
                index++;
            }
            if (index == unitStart)
            {
                return false;
            }

            string unit = value[unitStart..index];
            double multiplierSeconds = unit switch
            {
                "ns" => 1e-9,
                "us" or "µs" or "μs" => 1e-6,
                "ms" => 1e-3,
                "s" => 1.0,
                "m" => 60.0,
                "h" => 3600.0,
                _ => double.NaN,
            };
            if (double.IsNaN(multiplierSeconds))
            {
                return false;
            }

            totalSeconds += number * multiplierSeconds;
            if (double.IsInfinity(totalSeconds) || double.IsNaN(totalSeconds))
            {
                return false;
            }
            parsedAny = true;
        }

        if (!parsedAny || totalSeconds <= 0)
        {
            return false;
        }

        try
        {
            duration = TimeSpan.FromSeconds(totalSeconds);
        }
        catch (OverflowException)
        {
            return false;
        }

        return duration > TimeSpan.Zero && duration <= MaxDuration;
    }
}
