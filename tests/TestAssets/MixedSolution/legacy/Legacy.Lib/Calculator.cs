using System.Collections.Generic;
using System.Linq;
using Modern.Shared.Text;

namespace Legacy.Lib
{
    public class Calculator
    {
        public int Add(int a, int b)
        {
            return a + b;
        }

        public int Sum(IEnumerable<int> values)
        {
            return values.Aggregate(0, Add);
        }

        public string Describe(int value)
        {
            return TextUtilities.Shout(value.ToString());
        }

#if LEGACY_FEATURE
        public int Multiply(int a, int b)
        {
            return a * b;
        }
#endif

#if RELEASE_ONLY
        public int ReleaseOnly()
        {
            return 0;
        }
#endif
    }
}
