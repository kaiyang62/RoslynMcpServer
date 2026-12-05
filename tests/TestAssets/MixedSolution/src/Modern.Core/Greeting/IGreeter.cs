namespace Modern.Core.Greeting;

/// <summary>Produces greetings for people.</summary>
public interface IGreeter
{
    string Greet(Person person);
}
