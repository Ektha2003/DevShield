using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace DevShield.Analysis;

public static class AnalysisInputFingerprint
{
    public static string Compute(IEnumerable<string> orderedInputRevisions)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[sizeof(int)];
        foreach (var revision in orderedInputRevisions)
        {
            var bytes = Encoding.UTF8.GetBytes(revision);
            BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
            hash.AppendData(length);
            hash.AppendData(bytes);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
