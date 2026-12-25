using Hello.Lib;

using Xunit;

namespace Hello.Tests;

public sealed class GreetingTests
{
    [Fact]
    public void For_Nome_Cumprimenta() => Assert.Equal("Olá, Ana!", Greeting.For("Ana"));
}
