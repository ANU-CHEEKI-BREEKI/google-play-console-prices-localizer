using System.Security.Cryptography;

namespace ANU.APIs.GoogleDeveloperAPI.IAPManaging
{
    public static class ImageFiles
    {
        public static string Sha256Of(byte[] bytes)
            => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        public static string Sha256OfFile(string path)
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }

        public static bool IsPng(byte[] bytes)
            => bytes is [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, ..];

        public static bool IsJpeg(byte[] bytes)
            => bytes is [0xFF, 0xD8, 0xFF, ..];

        public static string ExtensionOf(byte[] bytes)
        {
            if (bytes is [0xFF, 0xD8, ..])
                return ".jpg";

            if (bytes is [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..])
                return ".webp";

            return ".png";
        }

        public static string? ContentTypeOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            _ => null,
        };

        public static (int Width, int Height)? SizeOf(byte[] bytes)
        {
            if (IsPng(bytes))
                return bytes.Length >= 24 ? (BigEndian32(bytes, 16), BigEndian32(bytes, 20)) : null;

            if (IsJpeg(bytes))
                return JpegSize(bytes);

            return null;
        }

        static (int Width, int Height)? JpegSize(byte[] bytes)
        {
            var i = 2;

            while (i + 9 < bytes.Length)
            {
                if (bytes[i] != 0xFF)
                {
                    i++;
                    continue;
                }

                var marker = bytes[i + 1];

                if (marker == 0xFF)
                {
                    i++;
                    continue;
                }

                if (marker is 0xD8 or 0x01 or >= 0xD0 and <= 0xD7)
                {
                    i += 2;
                    continue;
                }

                var length = (bytes[i + 2] << 8) | bytes[i + 3];

                if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                    return ((bytes[i + 7] << 8) | bytes[i + 8], (bytes[i + 5] << 8) | bytes[i + 6]);

                i += 2 + length;
            }

            return null;
        }

        static int BigEndian32(byte[] bytes, int offset)
            => (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];
    }
}
