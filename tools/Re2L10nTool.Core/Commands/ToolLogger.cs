namespace Re2L10nTool.Commands;

public interface IToolLogger
{
    void Info(string message = "");
    void Error(string message);
}

public sealed class ConsoleToolLogger : IToolLogger
{
    public static readonly ConsoleToolLogger Instance = new();
    public void Info(string message = "") => Console.WriteLine(message);
    public void Error(string message) => Console.Error.WriteLine(message);
}

public sealed class CallbackToolLogger(Action<string, bool> onLog) : IToolLogger
{
    public void Info(string message = "") => onLog(message, false);
    public void Error(string message) => onLog(message, true);
}
