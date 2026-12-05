namespace Modern.Core.Greeting;

public sealed class LoudGreeter(IGreeter inner) : IGreeter
{
    public string Greet(Person person) => inner.Greet(person).ToUpperInvariant();
}
