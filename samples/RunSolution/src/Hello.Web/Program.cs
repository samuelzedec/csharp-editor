using Hello.Lib;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/", () => Greeting.For("web"));

app.Run();
