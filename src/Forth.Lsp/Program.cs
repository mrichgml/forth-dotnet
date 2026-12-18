namespace Forth.Lsp;

internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Contains("--version"))
        {
            Console.WriteLine(typeof(Program).Assembly.GetName().Version);
            return 0;
        }
        // The protocol runs over stdin and stdout; anything else must go to stderr.
        var server = new LanguageServer(Console.OpenStandardInput(), Console.OpenStandardOutput());
        return server.Run();
    }
}
