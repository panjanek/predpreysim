using System.Globalization;
using HerdSim.Commands;
using HerdSim.Recipes;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

try
{
    switch (args.FirstOrDefault())
    {
        case "run": Command.Run(args[1..]); break;
        case "sweep": Command.Sweep(args[1..]); break;
        case "assay": Command.Assay(args[1..]); break;
        case "duel": Command.Duel(args[1..]); break;
        case "report": Command.Report(args[1..]); break;
        case "render": Command.Render(args[1..]); break;
        case "scout": Command.Scout(args[1..]); break;
        case "film": Command.Film(args[1..]); break;
        case "thumbnail": Command.Thumbnail(args[1..]); break;
        case "check": Command.Check(args[1..]); break;
        case null or "help" or "--help" or "-h": Console.WriteLine(Command.Help); break;
        default: throw new UserError($"Unknown command \"{args[0]}\".\n\n{Command.Help}");
    }
    return 0;
}
catch (UserError e)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
catch (AggregateException e) when (e.InnerExceptions.All(i => i is UserError))
{
    foreach (var inner in e.InnerExceptions)
        Console.Error.WriteLine(inner.Message);
    return 1;
}
