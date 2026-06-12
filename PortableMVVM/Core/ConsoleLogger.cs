namespace PortableMVVM.Core;
// 控制台日志实现
public class ConsoleLogger : ILogger
{
    private static readonly string TAG = "MVVM#";
    public void D(string message)
    {
        throw new NotImplementedException();
    }

    public void E(string message)
    {
        throw new NotImplementedException();
    }

    public void F(string message)
    {
        
         Console.WriteLine($"[{TAG}] [FATAL] {message}");
    }

    public void I(string message)
    {
        throw new NotImplementedException();
    }

    public void Log(string message)
    {
        Console.WriteLine($"[{TAG}] [LOG] {message}");
    }
}
