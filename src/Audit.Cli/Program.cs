using Audit.Cli;

try
{
    return await Commands.Build().Parse(args).InvokeAsync();
}
catch (InvalidDataException e)
{
    // An add-on that cannot be loaded stops every command, rather than being left out unnoticed.
    Console.Error.WriteLine($"error: {e.Message}");
    return 1;
}
