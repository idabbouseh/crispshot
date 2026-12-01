using System;
using System.Collections.Generic;

namespace CrispShot.Core.CommandLine;

public enum CommandKind
{
    /// <summary>No arguments: just start (or, for a second instance, say it is running).</summary>
    None,
    /// <summary>Run the action in <see cref="CommandLineRequest.ActionId"/>.</summary>
    Action,
    /// <summary>Open <see cref="CommandLineRequest.FilePath"/> in the editor.</summary>
    Edit,
    SelfTest,
    Invalid,
}

public sealed class CommandLineRequest
{
    public CommandKind Kind { get; private set; }
    public string? ActionId { get; private set; }
    public string? FilePath { get; private set; }
    public string? SelfTestDir { get; private set; }
    public string? SelfTestFilter { get; private set; }
    public string? Error { get; private set; }
    /// <summary>True when Windows started the app at sign-in (the Run value passes
    /// <c>--autostart</c>): stay in the tray and open no window.</summary>
    public bool StartedAtSignIn { get; private set; }

    public static CommandLineRequest None(bool startedAtSignIn = false) =>
        new CommandLineRequest { Kind = CommandKind.None, StartedAtSignIn = startedAtSignIn };
    public static CommandLineRequest ForAction(string id) => new CommandLineRequest { Kind = CommandKind.Action, ActionId = id };
    public static CommandLineRequest ForEdit(string path) => new CommandLineRequest { Kind = CommandKind.Edit, FilePath = path };
    public static CommandLineRequest Invalid(string error) => new CommandLineRequest { Kind = CommandKind.Invalid, Error = error };

    public static CommandLineRequest ForSelfTest(string dir, string? filter) =>
        new CommandLineRequest { Kind = CommandKind.SelfTest, SelfTestDir = dir, SelfTestFilter = filter };

    /// <summary>The arguments that recreate this request (used to forward it to the running instance).</summary>
    public IReadOnlyList<string> ToArguments()
    {
        switch (Kind)
        {
            case CommandKind.Action:
                foreach (var pair in CommandLineParser.Verbs)
                    if (pair.Value == ActionId) return pair.Key.Split(' ');
                throw new InvalidOperationException("No verb for action " + ActionId);
            case CommandKind.Edit:
                return new[] { "edit", FilePath! };
            case CommandKind.SelfTest:
                return SelfTestFilter == null ? new[] { "--selftest", SelfTestDir! } : new[] { "--selftest", SelfTestDir!, "--filter", SelfTestFilter };
            case CommandKind.None when StartedAtSignIn:
                return new[] { CommandLineParser.AutostartFlag };
            default:
                return new string[0];
        }
    }
}
