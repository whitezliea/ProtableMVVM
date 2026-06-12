namespace PortableMVVM.Core;
// 跨平台日志接口
public interface ILogger
{
    void Log(string message);
    void D(string message);
    void I(string message);
    void E(string message);
    void F(string message);
}
