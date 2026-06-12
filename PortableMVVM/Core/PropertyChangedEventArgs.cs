namespace PortableMVVM.Core;
//扩展事情参数 - 属性变更事件参数
public class PropertyChangedEventArgs
{
    public PropertyChangedEventArgs(string propertyName, object? parameter =null)
    {
        
        PropertyName = propertyName;
        Parameter = parameter;
    }

    public virtual string PropertyName {get;}

    public virtual object? Parameter {get;}
}
