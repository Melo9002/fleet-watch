using System.Buffers.Binary;
using System.Text.RegularExpressions;
using FleetWatch.Web.Configuration;

namespace FleetWatch.Web.Branding;

public sealed record ResolvedBranding(string DisplayName, string AccentColor, byte[]? Logo);

public static partial class BrandingResolver
{
    private const int MaxLogoBytes = 1024 * 1024;

    public static ResolvedBranding Resolve(BrandingSettings settings)
    {
        var name = settings.OrganizationName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 80 || name.Any(char.IsControl))
        {
            name = "FleetWatch";
        }

        var color = settings.AccentColor?.Trim();
        if (color is null || !HexColor().IsMatch(color))
        {
            color = "#2563eb";
        }

        return new(name, color, ReadLogo(settings.LogoPath));
    }

    private static byte[]? ReadLogo(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            !Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            using var file = File.OpenRead(path);
            if (file.Length is < 45 or > MaxLogoBytes)
            {
                return null;
            }

            var bytes = new byte[(int)file.Length];
            file.ReadExactly(bytes);
            return IsPng(bytes) ? bytes : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    // Validate the container and bound decoded dimensions before exposing the image.
    private static bool IsPng(ReadOnlySpan<byte> bytes)
    {
        if (!bytes[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            BinaryPrimitives.ReadUInt32BigEndian(bytes[8..12]) != 13 ||
            !bytes[12..16].SequenceEqual("IHDR"u8) ||
            BinaryPrimitives.ReadUInt32BigEndian(bytes[16..20]) is 0 or > 2048 ||
            BinaryPrimitives.ReadUInt32BigEndian(bytes[20..24]) is 0 or > 2048)
        {
            return false;
        }

        var hasImageData = false;
        var offset = 8;
        while (bytes.Length - offset >= 12)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(bytes[offset..]);
            if (length > bytes.Length - offset - 12)
            {
                return false;
            }

            var kind = bytes.Slice(offset + 4, 4);
            if (CalculateCrc(bytes.Slice(offset + 4, (int)length + 4)) !=
                BinaryPrimitives.ReadUInt32BigEndian(bytes[(offset + 8 + (int)length)..]))
            {
                return false;
            }

            hasImageData |= kind.SequenceEqual("IDAT"u8) && length > 0;
            offset += (int)length + 12;
            if (kind.SequenceEqual("IEND"u8))
            {
                return length == 0 && hasImageData && offset == bytes.Length;
            }
        }

        return false;
    }

    private static uint CalculateCrc(ReadOnlySpan<byte> chunk)
    {
        var crc = uint.MaxValue;
        foreach (var value in chunk)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
            }
        }

        return ~crc;
    }

    [GeneratedRegex(@"\A#[0-9a-fA-F]{6}\z")]
    private static partial Regex HexColor();
}
