

namespace PortableMVVM.Core;
//属性变更通知接口 --> 通知客户端属性值已经更改
public interface INotifyPropertyChanged
{
    // 属性值更改时发生。
     event PropertyChangedEventHandler PropertyChanged;    
}
