using System;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace FortTunnel.Guard;

internal readonly struct IpPrefix : IEquatable<IpPrefix>
{
    private static readonly IpPrefix[] SpecialPrefixes =
    [
        CreateUnchecked("0.0.0.0", 8),
        CreateUnchecked("127.0.0.0", 8),
        CreateUnchecked("169.254.0.0", 16),
        CreateUnchecked("224.0.0.0", 4),
        CreateUnchecked("240.0.0.0", 4),
        CreateUnchecked("::", 128),
        CreateUnchecked("::1", 128),
        CreateUnchecked("fe80::", 10),
        CreateUnchecked("fec0::", 10),
        CreateUnchecked("ff00::", 8),
    ];

    public IpPrefix(IPAddress address, int prefixLength)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        int maxBits = address.AddressFamily switch
        {
            AddressFamily.InterNetwork => 32,
            AddressFamily.InterNetworkV6 => 128,
            _ => throw new ArgumentException("unsupported address family", nameof(address)),
        };
        if (prefixLength < 0 || prefixLength > maxBits)
        {
            throw new ArgumentOutOfRangeException(nameof(prefixLength));
        }

        byte[] bytes = address.GetAddressBytes();
        int fullBytes = prefixLength / 8;
        int remainingBits = prefixLength % 8;
        if (fullBytes < bytes.Length)
        {
            if (remainingBits != 0)
            {
                int mask = 0xFF << (8 - remainingBits);
                bytes[fullBytes] &= (byte)mask;
                fullBytes++;
            }
            for (int i = fullBytes; i < bytes.Length; i++)
            {
                bytes[i] = 0;
            }
        }

        Address = new IPAddress(bytes);
        PrefixLength = prefixLength;
    }

    public IPAddress Address { get; }

    public int PrefixLength { get; }

    public bool IsIPv4 => Address.AddressFamily == AddressFamily.InterNetwork;

    public int MaxBits => IsIPv4 ? 32 : 128;

    public static bool TryParse(string? text, out IpPrefix prefix)
    {
        prefix = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string value = text.Trim();
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            value = value[1..^1].Trim();
        }

        int slash = value.IndexOf('/');
        string addressText;
        int prefixLength;
        if (slash >= 0)
        {
            if (value.IndexOf('/', slash + 1) >= 0)
            {
                return false;
            }
            addressText = value[..slash];
            if (!int.TryParse(value[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out prefixLength))
            {
                return false;
            }
        }
        else
        {
            addressText = value;
            prefixLength = -1;
        }

        if (!IPAddress.TryParse(addressText, out IPAddress? address))
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        int maxBits = address.AddressFamily switch
        {
            AddressFamily.InterNetwork => 32,
            AddressFamily.InterNetworkV6 => 128,
            _ => -1,
        };
        if (maxBits < 0)
        {
            return false;
        }
        if (prefixLength < 0)
        {
            prefixLength = maxBits;
        }
        if (prefixLength > maxBits)
        {
            return false;
        }

        try
        {
            prefix = new IpPrefix(address, prefixLength);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    public bool Overlaps(IpPrefix other)
    {
        if (IsIPv4 != other.IsIPv4)
        {
            return false;
        }

        int bits = Math.Min(PrefixLength, other.PrefixLength);
        byte[] left = Address.GetAddressBytes();
        byte[] right = other.Address.GetAddressBytes();
        int fullBytes = bits / 8;
        for (int i = 0; i < fullBytes; i++)
        {
            if (left[i] != right[i])
            {
                return false;
            }
        }
        int remainingBits = bits % 8;
        if (remainingBits == 0)
        {
            return true;
        }
        int mask = 0xFF << (8 - remainingBits);
        return (left[fullBytes] & mask) == (right[fullBytes] & mask);
    }

    public bool IsBlockable()
    {
        foreach (IpPrefix special in SpecialPrefixes)
        {
            if (Overlaps(special))
            {
                return false;
            }
        }
        return true;
    }

    public bool Equals(IpPrefix other)
    {
        return PrefixLength == other.PrefixLength && Address.Equals(other.Address);
    }

    public override bool Equals(object? obj)
    {
        return obj is IpPrefix other && Equals(other);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Address, PrefixLength);
    }

    public override string ToString()
    {
        return Address + "/" + PrefixLength.ToString(CultureInfo.InvariantCulture);
    }

    private static IpPrefix CreateUnchecked(string address, int prefixLength)
    {
        return new IpPrefix(IPAddress.Parse(address), prefixLength);
    }
}
