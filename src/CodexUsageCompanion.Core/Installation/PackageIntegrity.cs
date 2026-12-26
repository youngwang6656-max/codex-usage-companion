using System.Security.Cryptography;

namespace CodexUsageCompanion.Installation;

// A single .NET bundle, including native WPF libraries. Its footer detects corruption,
// not publisher identity. The release SHA-256 covers the whole download, footer included.
public static class PackageIntegrity
{
    private static ReadOnlySpan<byte> Magic => "CUC-WIN-X64-V1"u8;

    public static void Seal(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        byte[] digest = SHA256.HashData(stream);
        stream.Write(Magic);
        stream.Write(digest);
    }

    public static void Verify(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read,
            128 * 1024, FileOptions.SequentialScan);
        long remaining = stream.Length - Magic.Length - SHA256.HashSizeInBytes;
        if (remaining < 2 || stream.ReadByte() != 'M' || stream.ReadByte() != 'Z')
            throw new InvalidDataException("Incomplete Windows package.");

        stream.Position = 0;
        byte[] buffer = new byte[128 * 1024];
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        while (remaining > 0)
        {
            int count = (int)Math.Min(buffer.Length, remaining);
            stream.ReadExactly(buffer, 0, count);
            hash.AppendData(buffer, 0, count);
            remaining -= count;
        }
        stream.ReadExactly(buffer, 0, Magic.Length + SHA256.HashSizeInBytes);
        if (!buffer.AsSpan(0, Magic.Length).SequenceEqual(Magic) ||
            !hash.GetHashAndReset().AsSpan().SequenceEqual(buffer.AsSpan(Magic.Length, SHA256.HashSizeInBytes)))
            throw new InvalidDataException("Package checksum mismatch.");
    }
}
