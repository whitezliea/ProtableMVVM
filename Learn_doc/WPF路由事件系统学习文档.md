# WPF 路由事件系统 — 深度学习文档

> 基于 WPF 6.0.33 源码的路由事件注册、路由构建、事件传播、类处理器与实例处理器、Handled 机制的完整剖析

---

## 目录

1. [系统全景](#1-系统全景)
2. [事件注册：RoutedEvent 与 EventManager](#2-事件注册routedevent-与-eventmanager)
3. [处理器注册：实例级与类级](#3-处理器注册实例级与类级)
4. [路由构建：从视觉树到 EventRoute](#4-路由构建从视觉树到-eventroute)
5. [事件传播：InvokeHandlers 与三种路由策略](#5-事件传播invokehandlers-与三种路由策略)
6. [Handled 机制与 handledEventsToo](#6-handled-机制与-handledeventstoo)
7. [视觉树与逻辑树分支处理](#7-视觉树与逻辑树分支处理)
8. [样式与模板中的事件处理器](#8-样式与模板中的事件处理器)
9. [完整时序图](#9-完整时序图)
10. [策略总结](#10-策略总结)
11. [关键数据结构](#11-关键数据结构)

---

## 1. 系统全景

WPF 路由事件系统解决的核心问题是：**组合式 UI 中，子控件的事件如何被父控件感知和处理？**

传统 CLR 事件是"点对点"的——只有事件源和订阅者。但 WPF 的控件是组合式的：一个 Button 内部有 Border、ContentPresenter、TextBlock 等多层嵌套元素。用户点击 TextBlock 时，Button 需要知道"我被点击了"。

路由事件让事件沿着 UI 元素树**传播**，每一层的元素都有机会处理事件。

### 1.1 三种路由策略

```
【隧道 Tunnel】事件从根到源（父→子），前缀 "Preview"
  Window → Grid → StackPanel → Button → TextBlock
  PreviewMouseDown 依次触发

【冒泡 Bubble】事件从源到根（子→父），最常用
  TextBlock → Button → StackPanel → Grid → Window
  MouseDown 依次触发

【直接 Direct】仅在源元素触发，类似 CLR 事件
  TextBlock
  仅 TextBlock 处理
```

### 1.2 系统分层

```
┌──────────────────────────────────────────────────────┐
│  Layer 5: 样式/模板处理器 — 从 Style/Template 注入    │
│  AddToEventRouteCore → AddStyleHandlersToEventRoute   │
├──────────────────────────────────────────────────────┤
│  Layer 4: 事件传播 — InvokeHandlers 按策略调用         │
│  冒泡正向 / 隧道反向 / 直接单点                        │
├──────────────────────────────────────────────────────┤
│  Layer 3: 路由构建 — BuildRouteHelper 遍历树           │
│  收集类处理器 + 实例处理器 + 分支节点                   │
├──────────────────────────────────────────────────────┤
│  Layer 2: 处理器注册 — 实例级 / 类级                   │
│  EventHandlersStore / ClassHandlersStore              │
├──────────────────────────────────────────────────────┤
│  Layer 1: 事件注册 — RoutedEvent + EventManager       │
│  全局注册表 + 全局索引分配                              │
└──────────────────────────────────────────────────────┘
```

---

## 2. 事件注册：RoutedEvent 与 EventManager

### 2.1 RoutedEvent 类

`RoutedEvent` 是一个 `sealed` 类，每个实例代表一个全局唯一的路由事件。与 `DependencyProperty` 类似，采用**全局注册表模式**。

```csharp
public sealed class RoutedEvent
{
    private string _name;                    // 事件名称
    private RoutingStrategy _routingStrategy; // 路由策略
    private Type _handlerType;               // 处理器委托类型
    private Type _ownerType;                 // 拥有者类型
    private int _globalIndex;                // 全局唯一索引

    // 公共属性
    public string Name { get; }
    public RoutingStrategy RoutingStrategy { get; }
    public Type HandlerType { get; }
    public Type OwnerType { get; }
    internal int GlobalIndex { get; }

    // 允许其他类型复用此事件（类似 DP 的 AddOwner）
    public RoutedEvent AddOwner(Type ownerType);
}
```

**为什么用全局索引？** 与 DependencyProperty 的 `GlobalIndex` 一样，`RoutedEvent.GlobalIndex` 用于在 `FrugalMap`、`EventHandlersStore` 等高性能存储结构中作为键，实现 O(1) 查找。

### 2.2 EventManager.RegisterRoutedEvent

注册流程从 `EventManager` 的公共 API 进入，委托给内部类 `GlobalEventManager`：

```
EventManager.RegisterRoutedEvent(name, routingStrategy, handlerType, ownerType)
    │
    ▼
GlobalEventManager.RegisterRoutedEvent(name, routingStrategy, handlerType, ownerType)
    │
    ├→ lock (Synchronized)                    ← 线程安全
    │
    ├→ 创建 RoutedEvent 实例（internal 构造函数）
    │   分配全局索引：GetNextAvailableGlobalIndex()
    │   _globalIndexToEventMap[globalIndex] = routedEvent
    │   _countRoutedEvents++
    │
    ├→ AddOwner(routedEvent, ownerType)       ← 注册到类型查找表
    │
    └→ 返回 RoutedEvent 实例
```

### 2.3 全局注册表的数据结构

```
GlobalEventManager（内部静态类）
    │
    ├─ _dTypedRoutedEventList: DTypeMap         ← DependencyObject 子类的事件查找
    │    以 DependencyObjectType.Id 为键
    │    Id < entryCount → 数组直接索引（O(1)）
    │    Id >= entryCount → 哈希表回退
    │
    ├─ _ownerTypedRoutedEventList: Hashtable     ← 非 DependencyObject 类型的事件查找
    │
    ├─ _dTypedClassListeners: DTypeMap          ← 类处理器的存储
    │
    ├─ _globalIndexToEventMap: ArrayList        ← 全局索引 → RoutedEvent 映射
    │
    ├─ _countRoutedEvents: int                  ← 已注册事件总数
    │
    └─ Synchronized: object                     ← 全局同步锁
```

### 2.4 DTypeMap —— 高性能类型映射

`DTypeMap` 是 WPF 内部优化的哈希表，专门用于 `DependencyObjectType` 到数据的映射：

```
DTypeMap(entryCount)
    │
    ├─ _entries: object[]          ← 固定大小数组，前 entryCount 个类型直接索引
    │   _entries[dType.Id] = value    O(1) 查找
    │
    ├─ _overFlow: Hashtable        ← 溢出哈希表，超出范围的类型使用哈希查找
    │   _overFlow[dType] = value      O(1) 平均查找
    │
    └─ _activeDTypes: ItemStructList<DependencyObjectType>  ← 活跃类型列表
         用于遍历和清理
```

**为什么需要 DTypeMap？** WPF 核心类型（Button、TextBox、Grid 等）的 `DependencyObjectType.Id` 是连续的小整数，直接用数组索引比哈希表更快。自定义类型的 Id 可能超出数组范围，此时回退到哈希表。

### 2.5 AddOwner —— 事件复用

一个路由事件可以被多个类型"拥有"，典型场景：

```csharp
// ButtonBase 注册 ClickEvent
public static readonly RoutedEvent ClickEvent =
    EventManager.RegisterRoutedEvent("Click", RoutingStrategy.Bubble,
        typeof(RoutedEventHandler), typeof(ButtonBase));

// RadioButton 复用 ClickEvent
public static readonly RoutedEvent ClickEvent =
    ButtonBase.ClickEvent.AddOwner(typeof(RadioButton));
```

`AddOwner` 在全局注册表中添加新的名称映射，指向**同一个** `RoutedEvent` 实例。

---

## 3. 处理器注册：实例级与类级

WPF 路由事件有两种处理器注册方式，它们的存储、查找和调用时机都不同：

### 3.1 实例级处理器

通过 `AddHandler` / `RemoveHandler` 在特定对象实例上注册：

```csharp
button.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnClick));
```

**存储结构：EventHandlersStore**

```
UIElement 实例
    │
    └─ EventHandlersStore (存储在 UncommonField 中)
         │
         ├─ _entries: FrugalMap
         │    键: RoutedEvent.GlobalIndex (int)
         │    值: FrugalObjectList<RoutedEventHandlerInfo>
         │
         ├─ [ClickEvent.GlobalIndex=42] → FrugalObjectList<RoutedEventHandlerInfo>
         │    ├─ RoutedEventHandlerInfo(handler1, handledEventsToo=false)
         │    └─ RoutedEventHandlerInfo(handler2, handledEventsToo=true)
         │
         └─ [MouseDownEvent.GlobalIndex=7] → FrugalObjectList<RoutedEventHandlerInfo>
              └─ RoutedEventHandlerInfo(handler3, handledEventsToo=false)
```

**FrugalMap 的优化策略：** 针对少量条目（1~3个）使用紧凑数组，大量条目自动切换到哈希表。大多数 UI 元素只注册少数事件处理器，这个优化显著减少了内存占用。

**AddHandler 流程：**

```
UIElement.AddHandler(routedEvent, handler, handledEventsToo)
    │
    ├→ 参数验证（handler 类型必须匹配 RoutedEvent.HandlerType）
    │
    ├→ EnsureEventHandlersStore()           ← 懒初始化存储
    │   如果 store 不存在 → 创建并存储到 UncommonField
    │
    └→ store.AddRoutedEventHandler(routedEvent, handler, handledEventsToo)
         ├→ 创建 RoutedEventHandlerInfo(handler, handledEventsToo)
         ├→ 查找/创建该事件的 FrugalObjectList
         └→ 添加到列表末尾
```

### 3.2 类级处理器

通过 `EventManager.RegisterClassHandler` 在**类型级别**注册，该类型的所有实例都会自动调用：

```csharp
EventManager.RegisterClassHandler(typeof(MyButton), Button.ClickEvent,
    new RoutedEventHandler(OnClassClick));
```

**存储结构：ClassHandlersStore + DTypeMap**

```
GlobalEventManager._dTypedClassListeners: DTypeMap
    │
    ├─ [ButtonBase.DependencyObjectType.Id] → ClassHandlersStore
    │     │
    │     ├─ _eventHandlersList: ItemStructList<ClassHandlers>
    │     │    ├─ ClassHandlers {
    │     │    │    RoutedEvent = ClickEvent
    │     │    │    Handlers = RoutedEventHandlerInfoList {
    │     │    │        Handlers = [handler_A, handler_B]    ← ButtonBase 自身的类处理器
    │     │    │        Next ──────────────────────────────────┐
    │     │    │    }                                          │
    │     │    │    HasSelfHandlers = true                     │
    │     │    }                                              │
    │     │                                                   │
    │     └─ ...                                              │
    │                                                          │
    └─ [Button.DependencyObjectType.Id] → ClassHandlersStore  │
          │                                                    │
          └─ _eventHandlersList: ItemStructList<ClassHandlers> │
               ├─ ClassHandlers {                              │
               │    RoutedEvent = ClickEvent                   │
               │    Handlers = RoutedEventHandlerInfoList {    │
               │        Handlers = [handler_C]  ← Button 自身  │
               │        Next ──────────────────────┘ 继承自 ButtonBase
               │    }                                          │
               │    HasSelfHandlers = true                      │
               }                                              │
               └─ ...
```

**RoutedEventHandlerInfoList 链表结构：**

```csharp
internal class RoutedEventHandlerInfoList
{
    internal RoutedEventHandlerInfo[] Handlers;   // 本类的处理器数组
    internal RoutedEventHandlerInfoList Next;     // 基类的处理器链表（继承）
}
```

**链表合并继承链：** 当查找 Button 的 ClickEvent 类处理器时，得到：

```
[handler_C] (Button 自身) → [handler_A, handler_B] (继承自 ButtonBase)
```

类处理器按**派生类先、基类后**的顺序排列，确保派生类有机会先处理。

### 3.3 类处理器的注册与子类更新

```
EventManager.RegisterClassHandler(classType, routedEvent, handler, handledEventsToo)
    │
    ▼
GlobalEventManager.RegisterClassHandler(classType, routedEvent, handler, handledEventsToo)
    │
    ├→ 验证 classType 必须是 UIElement/ContentElement/UIElement3D 或其子类
    │
    ├→ 转换为 DependencyObjectType
    │
    ├→ lock (Synchronized)
    │
    ├→ 查找/创建 classType 的 ClassHandlersStore
    │
    ├→ store.AddToExistingHandlers(index, handler, handledEventsToo)
    │   ├→ 创建 RoutedEventHandlerInfo
    │   ├→ 如果 HasSelfHandlers==false → 创建新的链表节点，Next 指向基类链表
    │   └→ 如果 HasSelfHandlers==true  → 追加到当前节点的 Handlers 数组
    │
    └→ UpdateSubClassHandlers(routedEvent, newHandlersList)
         遍历所有已注册的子类类型
         如果子类的处理器链表引用了旧的基类链表 → 更新 Next 指针
```

**为什么需要 UpdateSubClassHandlers？** 当你为 ButtonBase 新增类处理器后，Button 的处理器链表（通过 Next 指针引用了 ButtonBase 的旧链表）需要更新为新的链表。这确保了类处理器的继承链始终正确。

### 3.4 类处理器 vs 实例处理器——调用顺序

当事件路由到某个元素时，处理器按以下顺序调用：

```
1. 类处理器（派生类 → 基类）  ← 最先调用
2. 实例处理器（按注册顺序）   ← 其次调用
```

**为什么类处理器优先？** 类处理器是"类型级行为"，通常用于实现控件的内建行为（如 Button 的 Click 触发逻辑），不应被实例处理器覆盖。如果实例处理器先执行，可能会干扰控件的内建逻辑。

---

## 4. 路由构建：从视觉树到 EventRoute

### 4.1 入口：RaiseEvent

```
UIElement.RaiseEvent(args)
    │
    ▼
RaiseEventImpl(sender, args)
    │
    ├→ route = EventRouteFactory.FetchObject(args.RoutedEvent)   ← 从对象池获取 EventRoute
    │
    ├→ args.Source = sender                                      ← 设置事件源
    │
    ├→ BuildRouteHelper(sender, route, args)                     ← 构建路由
    │
    ├→ route.InvokeHandlers(sender, args)                        ← 沿路由调用处理器
    │
    ├→ args.Source = args.OriginalSource                         ← 恢复原始源
    │
    └→ EventRouteFactory.RecycleObject(route)                    ← 回收 EventRoute 到对象池
```

### 4.2 对象池：EventRouteFactory

```csharp
// 对象池实现（容量为 2 的栈）
private static Stack<EventRoute> _eventRouteStack = new Stack<EventRoute>(2);

internal static EventRoute FetchObject(RoutedEvent routedEvent)
{
    EventRoute route;
    if (_eventRouteStack.Count > 0)
    {
        route = _eventRouteStack.Pop();     // 复用已有实例
    }
    else
    {
        route = new EventRoute(routedEvent); // 创建新实例
    }
    return route;
}

internal static void RecycleObject(EventRoute route)
{
    route.Clear();                          // 清理引用
    _eventRouteStack.Push(route);           // 压回池中
}
```

**为什么池容量只有 2？** 正常场景下，事件处理是同步的——一个事件处理完毕后才开始下一个。只有在极少数情况下（如事件处理器中触发新事件）才会嵌套。容量 2 足以覆盖绝大多数场景，同时避免内存浪费。

### 4.3 BuildRouteHelper —— 路由构建核心

```
BuildRouteHelper(e, route, args)
    │
    ├→ 【策略：Direct 直接路由】
    │   只添加当前元素到路由
    │   uiElement.AddToEventRoute(route, args)
    │   return                                   ← 不遍历树
    │
    └→ 【策略：Bubble / Tunnel 冒泡或隧道】
        int cElements = 0;
        while (e != null)
        {
            if (cElements++ > MAX_ELEMENTS_IN_ROUTE)
                throw new InvalidOperationException("TreeLoop");  ← 防止无限循环

            uiElement.AddSynchronizedInputPreOpportunityHandler(route, args)  ← 输入同步前置

            uiElement.BuildRouteCore(route, args)    ← 让 FrameworkElement 处理逻辑树分支
                返回 continuePastCoreTree

            uiElement.AddToEventRoute(route, args)   ← 收集本元素的所有处理器

            uiElement.AddSynchronizedInputPostOpportunityHandler(route, args) ← 输入同步后置

            e = uiElement.GetUIParent(continuePastVisualTree)   ← 沿树向上移动
        }
```

### 4.4 AddToEventRoute —— 收集处理器

```
UIElement.AddToEventRoute(route, args)
    │
    ├→ 【1. 收集类处理器】
    │   classListeners = GlobalEventManager.GetDTypedClassListeners(
    │       this.DependencyObjectType, args.RoutedEvent)
    │
    │   while (classListeners != null)
    │   {
    │       for (i = 0; i < classListeners.Handlers.Length; i++)
    │           route.Add(this, classListeners.Handlers[i].Handler,
    │                     classListeners.Handlers[i].InvokeHandledEventsToo)
    │       classListeners = classListeners.Next    ← 沿继承链继续
    │   }
    │
    ├→ 【2. 收集实例处理器】
    │   store = this.EventHandlersStore
    │   if (store != null)
    │   {
    │       instanceListeners = store[args.RoutedEvent]
    │       for (i = 0; i < instanceListeners.Count; i++)
    │           route.Add(this, instanceListeners[i].Handler,
    │                     instanceListeners[i].InvokeHandledEventsToo)
    │   }
    │
    └→ 【3. 添加样式/模板处理器】（FrameworkElement 重写）
        AddToEventRouteCore(route, args)
        → AddStyleHandlersToEventRoute(...)
```

### 4.5 GetUIParent —— 遍历树的方向

```
UIElementHelper.GetUIParent(child, continuePastVisualTree)
    │
    ├→ myParent = child.InternalVisualParent        ← 首先尝试视觉树父级
    │
    ├→ parent = InputElement.GetContainingUIElement(myParent)
    │   过滤出有效的 UIElement / ContentElement / UIElement3D
    │
    └→ 如果 parent == null && continuePastVisualTree
         parent = InputElement.GetContainingInputElement(
             child.GetUIParentCore())               ← 回退到逻辑树父级
```

**continuePastVisualTree 的判断：** 由 `BuildRouteCore` 返回。当视觉树父级是"布局岛根节点"（如 Popup 内部），需要继续沿逻辑树向上遍历。

### 4.6 EventRoute 的数据结构

```
EventRoute
    │
    ├─ _routedEvent: RoutedEvent                    ← 关联的路由事件
    │
    ├─ _routeItemList: FrugalStructList<RouteItem>  ← 路由项列表（处理器+目标）
    │    ├─ RouteItem { Target=TextBlock,  HandlerInfo=... }
    │    ├─ RouteItem { Target=TextBlock,  HandlerInfo=... }
    │    ├─ RouteItem { Target=Button,     HandlerInfo=... }
    │    ├─ RouteItem { Target=Button,     HandlerInfo=... }
    │    ├─ RouteItem { Target=StackPanel, HandlerInfo=... }
    │    ├─ RouteItem { Target=Grid,       HandlerInfo=... }
    │    └─ RouteItem { Target=Window,     HandlerInfo=... }
    │
    ├─ _sourceItemList: FrugalStructList<SourceItem>  ← 源变更记录
    │    └─ SourceItem { StartIndex=2, Source=Button }  ← 从索引2开始，Source变为Button
    │
    └─ _branchNodeStack: Stack<BranchNode>            ← 分支节点栈
         └─ BranchNode { Node=Button, Source=TextBlock }  ← 记录分支点
```

**RouteItem 结构：**

```csharp
internal struct RouteItem
{
    private object _target;                      // 目标元素
    private RoutedEventHandlerInfo _routedEventHandlerInfo;  // 处理器信息

    internal void InvokeHandler(RoutedEventArgs routedEventArgs)
    {
        _routedEventHandlerInfo.InvokeHandler(_target, routedEventArgs);
    }
}
```

---

## 5. 事件传播：InvokeHandlers 与三种路由策略

### 5.1 冒泡路由（Bubble）—— 正向遍历

冒泡是最常用的策略，事件从源元素向根元素传播。

**路由项列表中的顺序（构建时按视觉树从内到外添加）：**

```
_index  Target        来源
  0     TextBlock     类处理器（ButtonBase → 类处理器（TextBlock））
  1     TextBlock     实例处理器
  2     Button        类处理器（ButtonBase → 类处理器（Button））
  3     Button        实例处理器
  4     StackPanel    类处理器
  5     StackPanel    实例处理器
  6     Grid          ...
  7     Window        ...
```

**调用顺序：** 正向遍历 `_routeItemList`，从 index=0 到最后一个。

```
InvokeHandlersImpl (Bubble)
    │
    for (i = 0; i < _routeItemList.Count; i++)
    {
        // 处理 Source 变更（跨分支节点时 Source 会变化）
        if (i >= endSourceChangeIndex)
            args.Source = GetBubbleSource(i, out endSourceChangeIndex)

        _routeItemList[i].InvokeHandler(args)    ← 调用处理器
    }
```

### 5.2 隧道路由（Tunnel）—— 反向遍历

隧道策略从根元素向源元素传播（`Preview` 事件），调用顺序与构建顺序**相反**。

**同样的路由项列表，隧道策略的调用顺序：**

```
_index  Target        调用顺序
  7     Window        ← 最先调用（最外层）
  6     Grid
  5     StackPanel
  4     StackPanel
  3     Button        ← ...
  2     Button
  1     TextBlock     ← 最后调用（最内层）
  0     TextBlock
```

**但同一 Target 内的处理器保持注册顺序：**

```
InvokeHandlersImpl (Tunnel)
    │
    endTargetIndex = _routeItemList.Count - 1

    while (endTargetIndex >= 0)
    {
        currTarget = _routeItemList[endTargetIndex].Target

        // 找到同一 Target 的范围 [startTargetIndex+1, endTargetIndex]
        startTargetIndex = endTargetIndex
        while (startTargetIndex >= 0 && _routeItemList[startTargetIndex].Target == currTarget)
            startTargetIndex--

        // 按正序调用同一 Target 的处理器
        for (i = startTargetIndex + 1; i <= endTargetIndex; i++)
        {
            args.Source = GetTunnelSource(i, out startSourceChangeIndex)
            _routeItemList[i].InvokeHandler(args)
        }

        endTargetIndex = startTargetIndex    ← 移动到上一个 Target
    }
```

**为什么同一 Target 内保持正序？** 因为类处理器必须先于实例处理器执行。如果反向调用同一 Target 的处理器，实例处理器会先于类处理器执行，破坏了调用优先级。

### 5.3 直接路由（Direct）—— 仅源元素

直接路由与普通 CLR 事件行为相同，只在源元素上触发。但仍然通过 `EventRoute` 机制执行，享受类处理器、`Handled` 机制等路由事件的优势。

### 5.4 隧道 + 冒泡的配对模式

WPF 的输入事件通常成对定义——隧道事件（Preview）在前，冒泡事件在后：

```
用户按下鼠标左键

  1. PreviewMouseDown（隧道：Window → Grid → StackPanel → Button → TextBlock）
     任一处理器设置 Handled=true → 停止传播，MouseDown 不触发

  2. MouseDown（冒泡：TextBlock → Button → StackPanel → Grid → Window）
     如果 PreviewMouseDown 未被处理，则触发
```

**配对的实现：** 隧道事件和冒泡事件是**独立的两个 RoutedEvent**，WPF 在输入系统的底层代码中先触发 Preview 版本，再根据 `Handled` 状态决定是否触发非 Preview 版本。

---

## 6. Handled 机制与 handledEventsToo

### 6.1 Handled 属性

```csharp
// RoutedEventArgs 中
public bool Handled
{
    get { return _flags[HandledIndex]; }
    set { _flags[HandledIndex] = value; }
}
```

`Handled` 是路由事件的**传播控制开关**：

- 任何处理器设置 `e.Handled = true` 后，后续处理器默认不再被调用
- 但标记了 `handledEventsToo=true` 的处理器**仍然会被调用**

### 6.2 InvokeHandler 的过滤逻辑

```csharp
// RoutedEventHandlerInfo.InvokeHandler
internal void InvokeHandler(object target, RoutedEventArgs routedEventArgs)
{
    // 两个条件满足其一即可调用：
    // 1. 事件未被处理（Handled == false）
    // 2. 处理器注册时指定了 handledEventsToo == true
    if ((routedEventArgs.Handled == false) || (_handledEventsToo == true))
    {
        if (_handler is RoutedEventHandler)
        {
            ((RoutedEventHandler)_handler)(target, routedEventArgs);
        }
        else
        {
            routedEventArgs.InvokeHandler(_handler, target);  // 虚方法调用
        }
    }
}
```

### 6.3 handledEventsToo 的使用场景

```csharp
// 默认：不接收已处理的事件
button.AddHandler(Button.ClickEvent, handler);

// 特殊：即使事件已被处理，仍然接收
button.AddHandler(Button.ClickEvent, handler, handledEventsToo: true);
```

**典型场景：** 自定义控件需要监听内部子控件的事件，即使子控件的默认处理器已经设置了 `Handled=true`。例如自定义 TextBox 需要监听 KeyDown，但 TextBox 的内建处理器可能已经将某些按键标记为已处理。

### 6.4 Handled 的传播影响

```
冒泡传播中：

  TextBlock handler: e.Handled = false  → 继续传播
  Button handler:    e.Handled = true   → 标记为已处理
  StackPanel handler: (默认不调用)        → 被跳过
  StackPanel handler: (handledEventsToo=true) → 仍然调用
  Grid handler:      (默认不调用)        → 被跳过
  Window handler:    (默认不调用)        → 被跳过
```

---

## 7. 视觉树与逻辑树分支处理

### 7.1 为什么需要分支处理？

WPF 有两棵树：
- **视觉树（Visual Tree）**：实际渲染的元素层次（含模板展开后的内部元素）
- **逻辑树（Logical Tree）**：XAML 声明的结构

这两棵树经常**不一致**。例如：
- `Button` 的逻辑子级是 `ContentPresenter`
- `Button` 的视觉子级可能是 `Border → ContentPresenter → TextBlock`

当冒泡路由沿视觉树向上遍历时，可能遇到"分支"——视觉树父级与逻辑树父级不同。需要**分支节点栈**来处理。

### 7.2 分支节点的推入与弹出

```
FrameworkElement.BuildRouteCoreHelper(route, args, shouldAddIntermediateElementsToRoute)
    │
    ├→ visualParent = VisualTreeHelper.GetParent(this)       ← 视觉树父级
    ├→ modelParent  = GetUIParentCore()                      ← 逻辑树父级
    │
    ├→ 【分支检测】if (visualParent != null && modelParent != null
    │                 && visualParent != modelParent)
    │     route.PushBranchNode(this, args.Source)             ← 记录分支点
    │     args.Source = visualParent                          ← 暂时沿视觉树
    │
    └→ 【分支恢复】当遍历到逻辑父级时
         branchNode = route.PeekBranchNode()
         if (branchNode != null && IsLogicalDescendent(branchNode))
             args.Source = route.PeekBranchSource()           ← 恢复逻辑树源
             route.PopBranchNode()                            ← 弹出分支点
             AddIntermediateElementsToRoute(...)               ← 补充中间元素
```

### 7.3 分支处理的数据结构

```
BranchNode 结构体：
    Node: object     ← 分支节点（逻辑树和视觉树分叉处的元素）
    Source: object    ← 分支时的 Source

SourceItem 结构体：
    StartIndex: int   ← 该 Source 在路由列表中的起始索引
    Source: object    ← Source 对象

分支节点栈：
    _branchNodeStack: Stack<BranchNode>    ← 后进先出
```

### 7.4 Source 变更的追踪

路由构建过程中，`args.Source` 可能因分支处理而变化。`EventRoute` 通过 `_sourceItemList` 记录每次 Source 变更：

```
构建路由时：

  _routeItemList:
    [0] Target=TextBlock    Source=TextBlock
    [1] Target=TextBlock    Source=TextBlock
    [2] Target=Border       Source=Border          ← 分支！Source 变了
    [3] Target=ContentPresenter  Source=ContentPresenter
    [4] Target=Button       Source=Button           ← 分支恢复！Source 回到 Button
    [5] Target=Button       Source=Button

  _sourceItemList:
    [0] SourceItem { StartIndex=2, Source=Border }
    [1] SourceItem { StartIndex=4, Source=Button }
```

**InvokeHandlers 时恢复 Source：** `GetBubbleSource` / `GetTunnelSource` 方法根据当前遍历索引从 `_sourceItemList` 中查找正确的 Source，确保每个处理器收到的 `args.Source` 是正确的。

---

## 8. 样式与模板中的事件处理器

### 8.1 样式中的事件处理器

XAML 中可以在 Style 的 EventSetter 中声明事件处理器：

```xml
<Style TargetType="Button">
    <EventSetter Event="Button.Click" Handler="OnButtonClick"/>
</Style>
```

### 8.2 AddToEventRouteCore —— 注入样式处理器

`FrameworkElement` 重写了 `AddToEventRouteCore`，在路由构建时将样式和模板中的事件处理器注入路由：

```
FrameworkElement.AddToEventRouteCore(route, args)
    │
    ▼
AddStyleHandlersToEventRoute(fe, fce, route, args)
    │
    ├→ 【1. 从 Style 中提取处理器】
    │   if (selfStyle?.EventHandlersStore != null)
    │       handlers = selfStyle.EventHandlersStore.GetRoutedEventHandlers(args.RoutedEvent)
    │       AddStyleHandlersToEventRoute(route, source, handlers)
    │
    ├→ 【2. 从 FrameworkTemplate 中提取处理器】
    │   if (selfFrameworkTemplate?.EventHandlersStore != null)
    │       handlers = selfFrameworkTemplate.EventHandlersStore.GetRoutedEventHandlers(args.RoutedEvent)
    │       AddStyleHandlersToEventRoute(route, source, handlers)
    │
    └→ 【3. 从 TemplatedParent 的模板中提取处理器】
        if (templatedParent != null)
            handlers = StyleHelper.GetChildRoutedEventHandlers(
                templateChildIndex, args.RoutedEvent,
                ref templatedParentTemplate.EventDependents)
            AddStyleHandlersToEventRoute(route, source, handlers)
```

### 8.3 处理器的完整调用顺序

当路由到达一个 FrameworkElement 时，所有处理器的调用顺序为：

```
1. 类处理器 —— 派生类 → 基类
   GlobalEventManager.GetDTypedClassListeners()

2. 实例处理器 —— 按注册顺序
   EventHandlersStore[routedEvent]

3. 样式处理器 —— Style.EventHandlersStore 中的处理器
   AddToEventRouteCore → selfStyle

4. 模板处理器 —— FrameworkTemplate.EventHandlersStore
   AddToEventRouteCore → selfFrameworkTemplate

5. TemplatedParent 模板处理器 —— 父模板中的子元素事件处理器
   AddToEventRouteCore → templatedParentTemplate
```

**为什么类处理器最先？** 类处理器实现控件的内建行为，必须首先执行。如果实例处理器或样式处理器先执行并设置 `Handled=true`，类处理器就无法执行了（除非 `handledEventsToo=true`）。

---

## 9. 完整时序图

### 9.1 事件注册时序

```
开发者代码               EventManager          GlobalEventManager         DTypeMap
   │                        │                       │                      │
   │ RegisterRoutedEvent()  │                       │                      │
   │───────────────────────→│                       │                      │
   │                        │ RegisterRoutedEvent() │                      │
   │                        │──────────────────────→│                      │
   │                        │                       │                      │
   │                        │                       │ lock(Synchronized)   │
   │                        │                       │────┐                 │
   │                        │                       │    │ 创建 RoutedEvent │
   │                        │                       │    │ 分配 GlobalIndex │
   │                        │                       │    │ 存入 _globalIndexToEventMap
   │                        │                       │←───┘                 │
   │                        │                       │                      │
   │                        │                       │ AddOwner()           │
   │                        │                       │─────────────────────→│
   │                        │                       │    存入 DTypeMap      │
   │                        │                       │←──────────────────────│
   │                        │                       │                      │
   │  ← RoutedEvent 实例    │                       │                      │
   │←───────────────────────│                       │                      │
```

### 9.2 处理器注册时序（类级 + 实例级）

```
开发者代码           EventManager       GlobalEventManager     ClassHandlersStore    UIElement
   │                    │                     │                      │                 │
   │ RegisterClassHandler()                   │                      │                 │
   │───────────────────→│                     │                      │                 │
   │                    │ RegisterClassHandler()                    │                 │
   │                    │────────────────────→│                      │                 │
   │                    │                     │ AddToExistingHandlers│                 │
   │                    │                     │─────────────────────→│                 │
   │                    │                     │  创建/追加 HandlerInfo│                 │
   │                    │                     │←─────────────────────│                 │
   │                    │                     │                      │                 │
   │                    │                     │ UpdateSubClassHandlers()               │
   │                    │                     │──────────────────────→│                 │
   │                    │                     │  更新子类的 Next 指针  │                 │
   │                    │                     │←──────────────────────│                 │
   │                    │                     │                      │                 │
   │                    │                     │                      │                 │
   │ AddHandler(ClickEvent, handler)          │                      │                 │
   │─────────────────────────────────────────────────────────────────────────────────→│
   │                    │                     │                      │  EnsureStore()  │
   │                    │                     │                      │  store.Add()    │
   │                    │                     │                      │                 │
```

### 9.3 冒泡路由事件触发的完整时序

```
TextBlock            EventRoute            BuildRouteHelper         AddToEventRoute        InvokeHandlers
   │                     │                       │                        │                      │
   │ RaiseEvent(args)    │                       │                        │                      │
   │────────────────────→│                       │                        │                      │
   │                     │                       │                        │                      │
   │  route = FetchObject()                      │                        │                      │
   │  args.Source = TextBlock                    │                        │                      │
   │                     │                       │                        │                      │
   │                     │ BuildRouteHelper()    │                        │                      │
   │                     │──────────────────────→│                        │                      │
   │                     │                       │                        │                      │
   │                     │                       │ ─── 遍历 TextBlock ───→│                      │
   │                     │                       │                        │                      │
   │                     │                       │   AddToEventRoute()    │                      │
   │                     │                       │───────────────────────→│                      │
   │                     │                       │                        │ 类处理器(TB)          │
   │                     │                       │                        │ route.Add(TB, h_cls) │
   │                     │                       │                        │ 实例处理器(TB)         │
   │                     │                       │                        │ route.Add(TB, h_ins) │
   │                     │                       │                        │ 样式处理器(TB)         │
   │                     │                       │                        │ route.Add(TB, h_sty) │
   │                     │                       │←───────────────────────│                      │
   │                     │                       │                        │                      │
   │                     │                       │ GetUIParent() → Button │                      │
   │                     │                       │                        │                      │
   │                     │                       │ ─── 遍历 Button ─────→│                      │
   │                     │                       │   AddToEventRoute()    │                      │
   │                     │                       │───────────────────────→│                      │
   │                     │                       │                        │ 类处理器(Btn)         │
   │                     │                       │                        │ route.Add(Btn,h_cls) │
   │                     │                       │                        │ 实例处理器(Btn)        │
   │                     │                       │                        │ route.Add(Btn,h_ins) │
   │                     │                       │←───────────────────────│                      │
   │                     │                       │                        │                      │
   │                     │                       │ GetUIParent() → StackPanel                    │
   │                     │                       │  ... 继续遍历到 Window  │                      │
   │                     │←──────────────────────│                        │                      │
   │                     │                       │                        │                      │
   │                     │ InvokeHandlers()      │                        │                      │
   │                     │────┐                  │                        │                      │
   │                     │    │ 冒泡：正向遍历    │                        │                      │
   │                     │    │                  │                        │                      │
   │                     │    │ [0] TB 类处理器   │                        │                      │
   │                     │    │   h_cls(TB, args) │                        │                      │
   │                     │    │                  │                        │                      │
   │                     │    │ [1] TB 实例处理器 │                        │                      │
   │                     │    │   h_ins(TB, args) │                        │                      │
   │                     │    │                  │                        │                      │
   │                     │    │ [2] Btn 类处理器  │                        │                      │
   │                     │    │   h_cls(Btn, args)│                        │                      │
   │                     │    │                  │                        │                      │
   │                     │    │ [3] Btn 实例处理器 │                        │                      │
   │                     │    │   h_ins(Btn, args)│  e.Handled=true ────→  │ 后续默认不调用      │
   │                     │    │                  │                        │                      │
   │                     │    │ [4] SP 类处理器   │                        │                      │
   │                     │    │   (跳过，Handled)  │                        │                      │
   │                     │    │                  │                        │                      │
   │                     │    │ [5] SP handledEventsToo处理器              │                      │
   │                     │    │   h_sp(Btn, args) │  (仍调用)              │                      │
   │                     │    │                  │                        │                      │
   │                     │    │ [6..N] 其余跳过    │                        │                      │
   │                     │←───┘                  │                        │                      │
   │                     │                       │                        │                      │
   │  RecycleObject(route)│                      │                        │                      │
   │                     │                       │                        │                      │
```

### 9.4 隧道 + 冒泡配对时序

```
Window                Grid                 StackPanel            Button              TextBlock
  │                    │                      │                     │                     │
  │═══════════════ PreviewMouseDown (隧道) ════════════════════════════════════════════│
  │                    │                      │                     │                     │
  │ 1. PreviewHandler  │                      │                     │                     │
  │   (Window最先)     │                      │                     │                     │
  │──────────────────→│                      │                     │                     │
  │                    │ 2. PreviewHandler    │                     │                     │
  │                    │   (Grid其次)         │                     │                     │
  │                    │─────────────────────→│                     │                     │
  │                    │                      │ 3. PreviewHandler   │                     │
  │                    │                      │   (StackPanel)      │                     │
  │                    │                      │────────────────────→│                     │
  │                    │                      │                     │ 4. PreviewHandler   │
  │                    │                      │                     │   (Button)          │
  │                    │                      │                     │────────────────────→│
  │                    │                      │                     │ 5. PreviewHandler   │
  │                    │                      │                     │   (TextBlock最后)   │
  │                    │                      │                     │                     │
  │                    │                      │                     │  如果 Handled=true  │
  │                    │                      │                     │  ══ 隧道停止 ══     │
  │                    │                      │                     │  MouseDown 不触发   │
  │                    │                      │                     │                     │
  │                    │                      │                     │  如果 Handled=false │
  │                    │                      │                     │                     │
  │─────────────────── MouseDown (冒泡) ──────────────────────────────────────────────│
  │                    │                      │                     │                     │
  │                    │                      │                     │ 1. MouseHandler     │
  │                    │                      │                     │   (TextBlock最先)   │
  │                    │                      │←────────────────────│                     │
  │                    │                      │ 2. MouseHandler     │                     │
  │                    │                      │   (StackPanel)      │                     │
  │                    │←─────────────────────│                     │                     │
  │                    │ 3. MouseHandler      │                     │                     │
  │                    │   (Grid)             │                     │                     │
  │←───────────────────│                      │                     │                     │
  │ 4. MouseHandler    │                      │                     │                     │
  │   (Window最后)     │                      │                     │                     │
```

---

## 10. 策略总结

### 10.1 注册与存储策略

| 策略 | 实现位置 | 解决的问题 |
|------|---------|-----------|
| **全局注册表** | GlobalEventManager + DTypeMap | 所有 RoutedEvent 全局唯一，按类型快速查找 |
| **全局索引** | RoutedEvent.GlobalIndex | 作为 FrugalMap 的键，O(1) 查找 |
| **DTypeMap 双层存储** | 数组 + Hashtable 回退 | 核心类型用数组 O(1)，自定义类型用哈希表 |
| **FrugalMap 紧凑存储** | EventHandlersStore | 少量条目时比哈希表更省内存 |
| **链表继承** | RoutedEventHandlerInfoList.Next | 类处理器沿继承链合并，避免数据复制 |
| **懒初始化** | EventHandlersStore (UncommonField) | 不注册处理器的元素零内存开销 |

### 10.2 路由构建策略

| 策略 | 实现位置 | 解决的问题 |
|------|---------|-----------|
| **对象池** | EventRouteFactory (容量=2) | 避免频繁创建/销毁 EventRoute |
| **视觉树优先遍历** | GetUIParent | 冒泡沿视觉树向上，必要时回退逻辑树 |
| **分支节点栈** | EventRoute._branchNodeStack | 处理视觉树和逻辑树的分叉 |
| **Source 变更追踪** | EventRoute._sourceItemList | 分支处理时 args.Source 正确切换 |
| **循环检测** | MAX_ELEMENTS_IN_ROUTE | 防止树结构异常导致无限遍历 |
| **中间元素补充** | AddIntermediateElementsToRoute | 逻辑树分支恢复后补充遗漏的元素 |

### 10.3 事件传播策略

| 策略 | 实现位置 | 解决的问题 |
|------|---------|-----------|
| **正向/反向遍历** | InvokeHandlersImpl | 冒泡从内到外，隧道从外到内 |
| **同 Target 正序** | 隧道中的目标分组 | 保证类处理器先于实例处理器 |
| **Handled 过滤** | RoutedEventHandlerInfo.InvokeHandler | 处理过的默认不再传播 |
| **handledEventsToo 穿透** | AddHandler 第三个参数 | 特殊场景需要接收已处理的事件 |
| **类处理器优先** | AddToEventRoute 顺序 | 控件内建行为先于外部逻辑 |

### 10.4 性能优化策略

| 策略 | 效果 |
|------|------|
| **对象池复用 EventRoute** | 避免每次事件触发都 GC |
| **FrugalMap / FrugalList** | 少量条目时不分配哈希表，用紧凑数组 |
| **DTypeMap 数组直接索引** | 核心 WPF 类型 O(1) 查找 |
| **GlobalIndex 整数键** | 比 RoutedEvent 对象引用更高效的哈希 |
| **懒初始化 EventHandlersStore** | 不注册处理器的元素零存储开销 |
| **路由项一次性构建** | 所有处理器在构建阶段收集，传播阶段纯遍历 |

---

## 11. 关键数据结构

### 11.1 存储结构总览

```
┌─────────────────────────────────────────────────────────────────┐
│  GlobalEventManager（全局静态）                                   │
│                                                                 │
│  _dTypedRoutedEventList: DTypeMap                               │
│    [ButtonBase.DType.Id] → RoutedEvent[] { ClickEvent, ... }    │
│    [UIElement.DType.Id]  → RoutedEvent[] { MouseDown, ... }     │
│                                                                 │
│  _dTypedClassListeners: DTypeMap                                │
│    [ButtonBase.DType.Id] → ClassHandlersStore                   │
│         ├─ ClickEvent → RoutedEventHandlerInfoList               │
│         │              Handlers=[h1, h2]                        │
│         │              Next → (基类链表)                          │
│         └─ ...                                                  │
│                                                                 │
│  _globalIndexToEventMap: ArrayList                              │
│    [0] → MouseDownEvent                                         │
│    [1] → MouseUpEvent                                           │
│    [2] → ClickEvent                                             │
│    ...                                                          │
└─────────────────────────────────────────────────────────────────┘

┌─────────────────────────────────────────────────────────────────┐
│  UIElement 实例                                                  │
│                                                                 │
│  EventHandlersStore (UncommonField)                             │
│    FrugalMap:                                                    │
│    [ClickEvent.GlobalIndex=2] → FrugalObjectList<HandlerInfo>   │
│      ├─ RoutedEventHandlerInfo(handler_A, handledEventsToo=false)│
│      └─ RoutedEventHandlerInfo(handler_B, handledEventsToo=true)│
│    [MouseDownEvent.GlobalIndex=0] → FrugalObjectList<HandlerInfo>│
│      └─ RoutedEventHandlerInfo(handler_C, handledEventsToo=false)│
└─────────────────────────────────────────────────────────────────┘

┌─────────────────────────────────────────────────────────────────┐
│  EventRoute（一次性使用，对象池管理）                               │
│                                                                 │
│  _routedEvent: ClickEvent                                       │
│                                                                 │
│  _routeItemList: FrugalStructList<RouteItem>                    │
│    [0] { Target=TextBlock,  HandlerInfo=类处理器_TBase }        │
│    [1] { Target=TextBlock,  HandlerInfo=类处理器_T }            │
│    [2] { Target=TextBlock,  HandlerInfo=实例处理器_1 }          │
│    [3] { Target=TextBlock,  HandlerInfo=实例处理器_2 }          │
│    [4] { Target=Button,     HandlerInfo=类处理器_BBase }        │
│    [5] { Target=Button,     HandlerInfo=类处理器_B }            │
│    [6] { Target=Button,     HandlerInfo=实例处理器_3 }          │
│    [7] { Target=Button,     HandlerInfo=样式处理器 }            │
│    [8] { Target=StackPanel, HandlerInfo=类处理器_SP }           │
│    [9] { Target=StackPanel, HandlerInfo=实例处理器_4 }          │
│                                                                 │
│  _sourceItemList: FrugalStructList<SourceItem>                  │
│    [0] { StartIndex=0, Source=TextBlock }                       │
│    [1] { StartIndex=4, Source=Button }                          │
│    [2] { StartIndex=8, Source=StackPanel }                      │
│                                                                 │
│  _branchNodeStack: Stack<BranchNode>                            │
│    (空 — 此例无分支)                                             │
└─────────────────────────────────────────────────────────────────┘
```

### 11.2 处理器调用顺序规则

```
路由到达某个元素时的处理器调用顺序：

  ┌─────────────────────────────────────────────────┐
  │  ① 基类类处理器（最远基类 → 最近基类）            │
  │     RoutedEventHandlerInfoList.Next 链表逆序     │
  │  ─────────────────────────────────────────────── │
  │  ② 当前类类处理器                                │
  │     RoutedEventHandlerInfoList.Handlers          │
  │  ─────────────────────────────────────────────── │
  │  ③ 实例处理器（按 AddHandler 注册顺序）           │
  │     EventHandlersStore[routedEvent]              │
  │  ─────────────────────────────────────────────── │
  │  ④ Style 中的事件处理器                           │
  │     Style.EventHandlersStore                     │
  │  ─────────────────────────────────────────────── │
  │  ⑤ Template 中的事件处理器                        │
  │     FrameworkTemplate.EventHandlersStore          │
  │  ─────────────────────────────────────────────── │
  │  ⑥ TemplatedParent 模板中的子元素事件处理器        │
  │     StyleHelper.GetChildRoutedEventHandlers      │
  └─────────────────────────────────────────────────┘
```

### 11.3 冒泡 vs 隧道的遍历差异

```
冒泡（Bubble）：
  路由列表 = [Window, Grid, SP, Button, TextBlock]   ← 构建顺序：从内到外
  遍历方向 = 正向（0 → N）
  调用顺序 = TextBlock → Button → SP → Grid → Window

隧道（Tunnel）：
  路由列表 = [Window, Grid, SP, Button, TextBlock]   ← 同样的构建顺序
  遍历方向 = 反向（N → 0），但同一 Target 内正序
  调用顺序 = Window → Grid → SP → Button → TextBlock
```

---

## 核心设计思想总结

**1. 构建-传播两阶段分离**

路由事件的执行分为两个清晰阶段：
- **构建阶段（BuildRouteHelper）**：遍历元素树，收集每个元素的所有处理器（类级+实例级+样式级），按顺序添加到 `EventRoute` 中。同时处理视觉树/逻辑树分支，记录 Source 变更。
- **传播阶段（InvokeHandlers）**：纯遍历 `EventRoute` 列表，根据策略（正向/反向）调用处理器。

这种分离的优势：传播阶段无需访问元素树，所有信息已预先收集。传播逻辑极其简洁——就是遍历列表。

**2. 类处理器保证控件内建行为优先**

类处理器通过类型继承链自动管理，且始终在实例处理器之前调用。这保证了控件的核心行为不会被外部代码意外覆盖。例如 Button 的 Click 触发逻辑是类处理器，即使用户在实例上注册了 Click 处理器并设置 `Handled=true`，Button 仍然可以正常工作。

**3. Handled 提供可控的传播中断**

`Handled` 机制让任何层级的处理器都能中断事件传播，这是路由事件与普通 CLR 事件的核心区别之一。而 `handledEventsToo` 为特殊场景提供了"穿透"能力，避免了 `Handled` 机制的过度限制。

**4. 分支节点栈解决双树不一致**

视觉树和逻辑树的不一致是 WPF 组合式 UI 的必然结果。分支节点栈通过记录"分叉点"和"恢复点"，让冒泡/隧道路由在两棵树之间无缝切换，确保事件传播路径的完整性。
