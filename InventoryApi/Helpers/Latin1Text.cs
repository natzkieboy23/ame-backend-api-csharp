using System.Text;

namespace InventoryApi.Helpers;

/// <summary>
/// MySQL's latin1 character set is Windows-1252. In strict mode, saving any other
/// character (for example the peso sign or an emoji) fails with an error.
/// </summary>
public static class Latin1Text
{
    private static readonly Encoding Windows1252 =
        CodePagesEncodingProvider.Instance.GetEncoding(
            1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!;

    public static bool CanStore(string? text)
    {
        if (string.IsNullOrEmpty(text)) return true;

        try
        {
            Windows1252.GetByteCount(text);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }
}
