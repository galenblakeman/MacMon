using MacMon.Cli;

try
{
    args = CliText.Initialize(args);
    return await CliCommand.Create().Parse(args.Length == 0 ? ["watch"] : args).InvokeAsync();
}
catch (ArgumentException error)
{
    await Console.Error.WriteLineAsync(error.Message);
    return 2;
}
