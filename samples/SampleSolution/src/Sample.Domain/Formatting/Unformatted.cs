namespace Sample.Domain.Formatting;

// Mal formatado de propósito: a Fase 1A compara a formatação do servidor com a do `dotnet format`.
public static class Unformatted
{
public static int Sum( int a,int b )
    {
          if(a>b){return a+b;}
        return   b+a ;
    }

    public static string Describe(int value)=>value switch{
        0=>"zero",
            _=>"outro"
    };
}
