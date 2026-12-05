using System;
using Legacy.Lib;
using Legacy.Utils;
using ThirdParty;

namespace Legacy.App
{
    internal static class Program
    {
        private static void Main(string[] args)
        {
            var calculator = new Calculator();
            var total = calculator.Add(2, 3);
            var product = calculator.Multiply(2, 3);
            Console.WriteLine(StringHelper.Reverse(total.ToString()) + product);
            Console.WriteLine(new Formatter().Format(total));
            Console.WriteLine(new Reports.ReportBuilder().Build(calculator));
        }
    }
}
