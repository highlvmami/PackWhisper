using PackWhisper.Cli;

// `pwhisper` command line (O2). The commands live in CliApp so they can be tested.
var english = args.Contains("--en") || Environment.GetEnvironmentVariable("PWHISPER_LANG") == "en";
using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
Console.OutputEncoding = System.Text.Encoding.UTF8;
return await new CliApp(Console.Out, Console.Error, english).RunAsync(args.Where(a => a != "--en").ToArray(), cancel.Token);
