using MacMon.Cli;

return await CliCommand.Create().Parse(args.Length == 0 ? ["watch"] : args).InvokeAsync();
