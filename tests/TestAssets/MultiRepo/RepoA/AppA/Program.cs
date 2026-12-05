using System;
using Core;
using SharedLib;
using Vendor;

namespace AppA
{
    internal static class Program
    {
        private static void Main()
        {
            var text = new Formatter().Format(Clock.Now());
            Console.WriteLine(new Widget().Wrap(text));
        }
    }
}
