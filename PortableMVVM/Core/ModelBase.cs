using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Reflection;

namespace PortableMVVM.Core;
// 模型基类 --> 属性变更通知委托

    public delegate void PropertyChangedEventHandler(object sender, PropertyChangedEventArgs e);
public class ModelBase : INotifyPropertyChanged
{
    private static ILogger? _logger;

    // 设置全局日志记录器实例
    public static void SetLogger(ILogger logger)
    {
        _logger = logger;
    }

    // 获取当前日志记录器
    public static ILogger Logger => _logger ?? new ConsoleLogger();

    // 属性值更改时触发
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// 设置属性值。如果新值与旧值不同，则更新字段并触发 PropertyChanged 事件。
    /// </summary>
    /// <typeparam name="T">属性类型</typeparam>
    /// <param name="filed">属性后背字段的引用</param>
    /// <param name="value">属性的新值</param>
    /// <param name="propertyName">属性名称，由编译器自动填充</param>
    /// <returns>如果值已更改，返回true，否则返回false</returns>
    protected bool SetProperty<T>(ref T filed, T value, [CallerMemberName] string? propertyName = null)
    {
        Logger.Log($"{filed} , {value} , {propertyName}");
        if (value == null)
        {
            if (filed == null)
            {
                Logger.Log("null");
                return false;
            }
            else
            {
                filed = value;
                if (propertyName != null)
                {
                    RaiseProperyChanged(propertyName,value);
                }
                return true;
            }
        }

        Type valueType = value.GetType();
        bool isPrim = valueType.GetTypeInfo().IsPrimitive;

        if (isPrim && object.Equals(filed,value))
        {

            return false;
        }

        filed = value;

        if (propertyName != null)
        {
            RaiseProperyChanged(propertyName);
        }

        return true;
    }


    /// <summary>
    /// 手动触发 PropertyChanged 事件
    /// </summary>
    /// <param name="propertyName">变更的属性名称</param>
    /// <param name="parameter">额外参数</param>
    public  void RaiseProperyChanged(string propertyName, object? parameter = null)
    {
        Logger.Log($"RaiseProperyChanged, propertyName = {propertyName}");
        if (PropertyChanged != null)
        {
            PropertyChanged.Invoke(this, new PropertyChangedEventArgs(propertyName, parameter));
        }
    }
}
