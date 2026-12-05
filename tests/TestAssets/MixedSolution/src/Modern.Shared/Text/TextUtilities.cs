namespace Modern.Shared.Text
{
    public static class TextUtilities
    {
        public static string Shout(string value)
        {
            return value.ToUpperInvariant() + "!";
        }

#if NET8_0_OR_GREATER
        public static string ModernOnly()
        {
            return "net8";
        }
#endif
    }
}
