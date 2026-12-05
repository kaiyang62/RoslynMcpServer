using Modern.Core;
using Modern.Core.Greeting;

IGreeter greeter = new LoudGreeter(new Greeter());
Console.WriteLine(greeter.Greet(new Person("Ada", 36)));
