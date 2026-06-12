using System.Collections.Specialized;
using PortableMVVM.Binding;
using PortableMVVM.Collection;
using PortableMVVM.Core;

namespace PortableMVVM;


// 演示1：ModelBase 属性变更（自动触发）
public class UserViewModel : ModelBase
{
    private string? name;
    public string? Name
    {
        get => name;
        set => SetProperty(ref name, value); //自动触发触发PropertyChanged
    }

    private int age;
    public int Age
    {
        get => age;
        set => SetProperty(ref age, value); //自动触发
    }
}


// 演示2：EventMediator 事件总线（手动触发）
public static class EventNames
{
    public const string DataRefersh = "DataRefresh";
    public const string UserLogin = "UserLogin";
}

class Program
{
    static void Main(string[] args)
    {
        //初始化日志
        ModelBase.SetLogger(new ConsoleLogger());
        Demo1_PropertyChange();
        Demo2_EventMediator();
        Demo3_DataCollection();
        Demo4_BindData();
        Demo5_IntergratedFlow();
    }

    static void Demo1_PropertyChange()
    {
        // ModelBase 属性变更通知（自动触发）
        Console.WriteLine("演示1：");
        var user = new UserViewModel();
        user.PropertyChanged += (send,e) =>
        {
          Console.WriteLine($"通知的属性：{e.PropertyName} 已变更" + (e.Parameter != null ? $", 附加参数：{e.Parameter}":"无"));  
        };

        //设置属性 -自动触发 ProperyChanged
        user.Name = "Alice";
        user.Age = 25;

        //设置相同值-不触发通知
        Console.WriteLine("设置Age = 25,相同值，不应该触发通知");
        user.Age = 25;

        //手动触发通知
        Console.WriteLine("手动触发RaisePropertyChanged");
        user.RaiseProperyChanged("Status", new {OldStatus = "Offline", NewStatus = "Online"});

        Console.WriteLine($"结果：Name={user.Name}, Age = {user.Age}");
    }

    static void Demo2_EventMediator()
    {
        // EventMediator 事件总线（手动触发）
        Console.WriteLine("演示2：");
        EventMediator.SetEventScopeInCurNS(false);//全局模式，便于演示

        EventMediator.On(EventNames.DataRefersh, (para) =>
        {
            Console.WriteLine($"[订阅者1] 收到 DataRefresh 事件，参数：{para}");
        });

        EventMediator.On(EventNames.DataRefersh, (para) =>
        {
            Console.WriteLine($"[订阅者2] 收到 DataRefresh 事件，处理数据...");
        });

        EventMediator.On(EventNames.DataRefersh, (para) =>
        {
            Console.WriteLine($"[订阅者] 收到 UserLogin 事件，用户: {para}");
        });

        // 触发事件
        EventMediator.Trigger(EventNames.DataRefersh,new{Id= 123,Timestamp = DateTime.Now});
        EventMediator.Trigger(EventNames.UserLogin, "Alice");

        // 异常保护演示：一个订阅者抛异常不影响其他订阅者
        EventMediator.On("ErrorTest" , (para) =>
        {
           Console.WriteLine("[异常订阅者] 即将抛出异常...");
           throw new InvalidOperationException("模拟异常"); 
        });
        EventMediator.On("ErrorTest" , (para) =>
        {
           Console.WriteLine("[正常订阅者] 异常后依然能正常运行");
        });
        EventMediator.Trigger("ErrorTest", null);

        //清理
        EventMediator.Remove(EventNames.DataRefersh);
        EventMediator.Remove(EventNames.UserLogin);
        EventMediator.Remove("ErrorTest");
    }

    //演示3：datacollectionbase 集合变更通知
    static void Demo3_DataCollection()
    {
        Console.WriteLine("演示3：DataCollectionBase 集合变更通知");
        var collection = new DataCollectionBase();

        //订阅集合变更事件
        collection.CollectionChanged += (sender, e) =>
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add:
                    Console.WriteLine($" [集合通知] 添加项， 位置：{e.NewStartingIndex}");
                    break;
                case NotifyCollectionChangedAction.Remove:
                    Console.WriteLine($" [集合通知] 移除项， 位置：{e.OldStartingIndex}");
                    break;
                case NotifyCollectionChangedAction.Move:
                    Console.WriteLine($" [集合通知] 移动项，从{e.OldStartingIndex} 到 {e.NewStartingIndex}");
                    break;
                default:
                    break;
            }  
        };

        //插入数据 - 自动触发 CollectionChanged
        collection.InsertModel(0,"Item1");
        collection.InsertModel(1,"Item2");
        collection.InsertModel(2,"Item3");

        Console.WriteLine($" 集合大小：{collection.ModelSize}");

        // 移动数据
        collection.MoveModel(0,2);

        // 不触发事件的操作
        Console.WriteLine(" 静默添加 (sendEvent=false):");
        collection.AddModel("Item4");

        //移除数据
        collection.RemoveModel(0);

        Console.WriteLine($" 最终集合大小：{collection.ModelSize}");
    }

    static void Demo4_BindData()
    {
        //手动绑定
        Console.WriteLine("演示4");
        var user = new UserViewModel{Name = "Bob", Age = 30};

        // 定义属性类型常量
        const int PROP_NAME = 1;
        const int PROP_AGE = 2;

        // 创建绑定
        var bindData = new BindData((propertyType, propertyInfo, vm) =>
        {
            if (propertyInfo != null)
            {
                object? value = propertyInfo.GetValue(vm);
                Console.WriteLine($" [绑定回调] 属性类型={propertyType}, 属性名={propertyInfo.Name} ,值={value}");
            }
        });

        //建立绑定关系
        bindData.AddBindData(PROP_NAME,user,"Name");
        bindData.AddBindData(PROP_AGE,user,"Age");

        // 修改属性 -自动绑定回调通知
        Console.WriteLine(" 修改Name:");
        user.Name = "Charlie";

        Console.WriteLine(" 修改Age:");
        user.Age = 35;

        // 清理
        bindData.Dispose();
    }

    static void Demo5_IntergratedFlow()
    {
        Console.WriteLine("演示5：");
        // 演示5：综合流程 - 属性通知 + 事件总线 + 集合变更

        EventMediator.SetEventScopeInCurNS(false);

        var user = new UserViewModel {Name = "Dave", Age = 40};
        var collection = new DataCollectionBase();

        // 1.订阅属性变更 -> 发布事件
        user.PropertyChanged += (sender, e)=>
        {
            Console.WriteLine($" [属性变更] {e.PropertyName}");
            EventMediator.Trigger(EventNames.DataRefersh, e.PropertyName);
        };

        // 2. 订阅事件 -> 更新集合
        EventMediator.On(EventNames.DataRefersh, (para) =>
        {
            Console.WriteLine($" [事件响应] 收到刷新事件，更新集合");
            collection.InsertModel(collection.ModelSize, $"Updated_{para}");
        });

        // 3. 订阅集合变更 -> 日志输出
        collection.CollectionChanged += (sender, e) =>
        {
            Console.WriteLine($" [集合变更] Action={e.Action}, 集合大小={collection.ModelSize}");  
        };

        // 执行变更，观察完整数据流
        Console.WriteLine(" 修改 Name = 'Eve' :");
        user.Name = "Eve";

        Console.WriteLine(" 修改 Age = 45 :");
        user.Age = 45;

        Console.WriteLine($" 最终结果 Name = {user.Name}, Age = {user.Age}, 集合大小 = {collection.ModelSize}");

        // 清理
        EventMediator.Remove(EventNames.DataRefersh);
    }
}
