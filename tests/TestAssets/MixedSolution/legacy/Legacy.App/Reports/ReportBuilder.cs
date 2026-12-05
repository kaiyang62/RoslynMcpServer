using System.Linq;
using System.Xml.Linq;
using Legacy.Lib;

namespace Legacy.App.Reports
{
    public class ReportBuilder
    {
        public string Build(Calculator calculator)
        {
            var values = Enumerable.Range(1, 3).Select(i => calculator.Add(i, i));
            return new XElement("report", values.Select(v => new XElement("value", v))).ToString();
        }
    }
}
