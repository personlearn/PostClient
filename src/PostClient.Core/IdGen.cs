namespace PostClient.Core;

/// <summary>轻量 ULID 生成器：26 位 Crockford Base32，前 10 位为毫秒时间戳，后 16 位随机，按时间有序。</summary>
public static class IdGen
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static string NewId()
    {
        var time = (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Span<char> chars = stackalloc char[26];
        for (int i = 9; i >= 0; i--)
        {
            chars[i] = Alphabet[(int)(time & 31)];
            time >>= 5;
        }
        Span<byte> random = stackalloc byte[16];
        System.Security.Cryptography.RandomNumberGenerator.Fill(random);
        for (int i = 0; i < 16; i++)
            chars[10 + i] = Alphabet[random[i] & 31];
        return new string(chars);
    }
}