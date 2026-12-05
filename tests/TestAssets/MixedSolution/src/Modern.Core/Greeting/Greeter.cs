namespace Modern.Core.Greeting;

public sealed class Greeter : IGreeter
{
    public string Greet(Person person) => $"Hello, {person.Name}!";
}
