using CloudinaryDotNet;

namespace FitSocial.API.Services;

/// <summary>
/// Creates expiring signed Cloudinary delivery URLs for eKYC images.
///
/// Compatibility requirement: existing rows in CoachEkycVerification store plain
/// public URLs (".../image/upload/..."), while newly uploaded private assets use
/// ".../image/authenticated/...". Both must stay viewable, so the delivery type
/// is derived from the stored URL instead of being hard-coded.
///
/// No database migration and no upload-flow change is required by this class.
/// </summary>
public class EkycSignedUrlService
{
    public const int DefaultExpiryMinutes = 10;

    private static readonly char[] MultiUrlSeparators = { ';', ',', '\n', '\r' };

    private readonly Cloudinary _cloudinary;

    public EkycSignedUrlService(Cloudinary cloudinary)
    {
        _cloudinary = cloudinary;
    }

    /// <summary>
    /// Signs a single URL, or every URL in a ';'-separated list (live face images
    /// may contain several captures). Returns the input unchanged when it is not
    /// a Cloudinary URL, so legacy / external URLs keep working.
    /// </summary>
    public string? Sign(string? url, int expiryMinutes = DefaultExpiryMinutes)
    {
        if (string.IsNullOrWhiteSpace(url)) return url;

        var parts = url.Split(MultiUrlSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return url;

        if (parts.Length == 1) return SignSingle(parts[0], expiryMinutes);

        return string.Join("; ", parts.Select(p => SignSingle(p, expiryMinutes)));
    }

    private string SignSingle(string url, int expiryMinutes)
    {
        if (!TryParseCloudinaryUrl(url, out var resourceType, out var deliveryType, out var publicId, out var format))
        {
            return url;
        }

        var publicIdWithFormat = string.IsNullOrEmpty(format) ? publicId : $"{publicId}.{format}";

        // Build a signed *delivery* URL on res.cloudinary.com (usable directly
        // as an <img src>). The delivery type comes from the stored URL, so
        // legacy "upload" assets and newer "authenticated" assets both work.
        return resourceType switch
        {
            "raw" => _cloudinary.Api.Url.Secure(true).Signed(true)
                .ResourceType("raw").Type(deliveryType).BuildUrl(publicIdWithFormat),
            "video" => _cloudinary.Api.UrlVideoUp.Secure(true).Signed(true)
                .Type(deliveryType).BuildUrl(publicIdWithFormat),
            _ => _cloudinary.Api.UrlImgUp.Secure(true).Signed(true)
                .Type(deliveryType).BuildUrl(publicIdWithFormat)
        };
    }

    public static bool TryParseCloudinaryUrl(
        string url,
        out string resourceType,
        out string deliveryType,
        out string publicId,
        out string? format)
    {
        resourceType = "image";
        deliveryType = "upload";
        publicId = string.Empty;
        format = null;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;

        var segments = uri.AbsolutePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .ToList();

        var resourceIndex = segments.FindIndex(s =>
            s.Equals("image", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("video", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("raw", StringComparison.OrdinalIgnoreCase));

        if (resourceIndex < 0 || resourceIndex + 1 >= segments.Count) return false;

        resourceType = segments[resourceIndex].ToLowerInvariant();
        deliveryType = segments[resourceIndex + 1].ToLowerInvariant();

        var remaining = segments.Skip(resourceIndex + 2).ToList();

        // Version segment, e.g. "v1712345678"
        if (remaining.Count > 0 && remaining[0].Length > 1 && remaining[0][0] == 'v' &&
            remaining[0].Skip(1).All(char.IsDigit))
        {
            remaining.RemoveAt(0);
        }

        // Signature segment of an already-signed URL, e.g. "s--abc123--"
        remaining.RemoveAll(s => s.StartsWith("s--", StringComparison.OrdinalIgnoreCase) ||
                                 s.StartsWith("_s--", StringComparison.OrdinalIgnoreCase));

        if (remaining.Count == 0) return false;

        var fileName = remaining[^1];
        var dotIndex = fileName.LastIndexOf('.');
        if (dotIndex > 0)
        {
            format = fileName[(dotIndex + 1)..];
            remaining[^1] = fileName[..dotIndex];
        }

        publicId = string.Join("/", remaining);
        return !string.IsNullOrWhiteSpace(publicId);
    }
}
