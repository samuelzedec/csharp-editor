using Hello.Lib;

var name = Environment.GetEnvironmentVariable("HELLO_NAME") ?? "mundo";
Console.WriteLine($"\u001b[32m{Greeting.For(name)}\u001b[0m");
Console.WriteLine($"Argumentos: {string.Join(' ', args)}");

if (args.Contains("--ask"))
{
    Console.Write("Seu nome: ");
    var typed = Console.ReadLine();
    Console.WriteLine(Greeting.For(string.IsNullOrWhiteSpace(typed) ? name : typed));
}
