using System;
using System.Globalization;
using System.Text;

namespace Shared.Generator;

internal static class HintPrefix
{
    public static string Create(string baseName, string identity)
    {
        const int readableNameLimit = 32;

        var nameStart = identity.LastIndexOf('.') + 1;
        var readableNameLength = Math.Min(identity.Length - nameStart, readableNameLimit);

        var builder = new StringBuilder(baseName);
        for (var index = 0; index < readableNameLength; index++)
        {
            var character = identity[nameStart + index];
            var isAsciiLetterOrDigit = character is >= 'A' and <= 'Z'
                or >= 'a' and <= 'z'
                or >= '0' and <= '9';

            builder.Append(isAsciiLetterOrDigit ? character : '_');
        }

        builder.Append('_');

        using var sha256 = System.Security.Cryptography.SHA256.Create();
        var hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(identity));

        foreach (var value in hash)
        {
            builder.Append(value.ToString("x1", CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }
}
