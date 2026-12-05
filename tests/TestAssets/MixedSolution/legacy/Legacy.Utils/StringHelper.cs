namespace Legacy.Utils
{
    public static class StringHelper
    {
        public static string Reverse(string value)
        {
            var chars = value.ToCharArray();
            System.Array.Reverse(chars);
            return new string(chars);
        }
    }
}
