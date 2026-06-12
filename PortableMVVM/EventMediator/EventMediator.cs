namespace PortableMVVM.Core;
// 事件总线 

// - 事件处理委托
public delegate void _EventHandler(object? para);

/// <summary>
///  事件中介器，提供全局发布/订阅模型的事件总线。
/// 特性：
/// - 支持命名空间隔离，统一时间名在不同命名空间互不影响
/// - 异常保护，单个订阅者异常不影响其他订阅者
/// - 可通过 SetEventScopeInCurNS 控制是否启用命名空间隔离
/// </summary>
public class EventMediator
{
    private static char separator = '-';
    private static bool isScopeInCurNameSpce = true;

    //事件委托表，保存每个事件的所有处理器
    private static Dictionary<string, _EventHandler> eventTable = new Dictionary<string, _EventHandler>();

    /// <summary>
    /// 设置事件作用域是否限制在当前命名空间
    /// </summary>
    /// <param name="isOnlyInCurNS">true 表示事件仅在当前命名空间生效，false表示全局生效</param>
    public static void SetEventScopeInCurNS(bool isOnlyInCurNS = true)
    {
        isScopeInCurNameSpce = isOnlyInCurNS;
    }

    /// <summary>
    /// 注册事件回调
    /// </summary>
    /// <param name="eventBaseName">事件名称</param>
    /// <param name="eh">事件回调处理器</param>
    public static void On(string eventBaseName, _EventHandler eh)
    {
        string newEvName = concatEventName(eventBaseName);
        if (eventTable.ContainsKey(newEvName))
        {
            eventTable[newEvName] += eh;
        }
        else
        {
            eventTable.Add(newEvName, eh);
        }
    }


    /// <summary>
    /// 移除事件回调。如果指定回调则仅移除改回调，否则移除该事件的所有回调
    /// </summary>
    /// <param name="eventBaseName">事件名称</param>
    /// <param name="eh">要移除的回调处理器，null移除所有</param>
    public static void Remove(string eventBaseName, _EventHandler? eh = null)
    {
        string newEvName = concatEventName(eventBaseName);
        
        if (eventTable.ContainsKey(newEvName) && eventTable[newEvName] != null)
        {
            if (null == eh)
            {
                Delegate[] dtgs = eventTable[newEvName].GetInvocationList();
                foreach (Delegate actionItem in dtgs)
                {
                    _EventHandler action = (_EventHandler)actionItem;
                    eventTable[newEvName] -= action;
                }
            }
            else
            {
                eventTable[newEvName] -= eh;
            }

            if ( eventTable[newEvName] == null)
            {
                eventTable.Remove(newEvName);
            }
        }
    }

    /// <summary>
    ///  触发事件
    /// </summary>
    /// <param name="eventBaseName">事件名称</param>
    /// <param name="para">传递给事件处理器的参数</param>
    public static void Trigger(string eventBaseName, object? para = null)
    {
        string newEvName = concatEventName(eventBaseName);

        if (eventTable.ContainsKey(newEvName) && eventTable[newEvName] != null)
        {

            Delegate[] dtgs = eventTable[newEvName].GetInvocationList();
            foreach (Delegate actionItem in dtgs)
            {
                _EventHandler action = (_EventHandler)actionItem;
                try
                {
                    action.Invoke(para);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[EventMediator] Fatal!! event:{newEvName}'s callback [{action.Method.Name}()] throw exception = {ex.Message}");
                }

            }
        }

    }

    /// <summary>
    /// 通过反射获取调用者的命名空间
    /// </summary>
    /// <param name="depth"></param>
    /// <returns></returns>
    private static string getEventCallerNamespace(int depth = 1)
    {
        string ns = string.Empty;
        System.Diagnostics.StackTrace ss = new System.Diagnostics.StackTrace(true);
        System.Reflection.MethodBase mb = ss.GetFrame(depth + 1)?.GetMethod()!;
        ns = mb.DeclaringType!.Namespace!;
        return ns;
    }


    /// <summary>
    /// 拼接事件名： 命名空间 + 分隔符 + 事件名
    /// </summary>
    /// <param name="eventBaseName"></param>
    /// <returns></returns>
    private static string concatEventName(string eventBaseName)
    {
        if (isScopeInCurNameSpce == false)
        {
            return eventBaseName;
        }
        else
        {
            string ns = getEventCallerNamespace(2);
            return ns + separator + eventBaseName;
        }
    }
}
