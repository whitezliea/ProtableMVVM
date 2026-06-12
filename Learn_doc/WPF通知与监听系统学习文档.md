# WPF 通知与监听系统 — 深度学习文档

> 基于 WPF 6.0.33 源码的属性变更通知、弱事件监听、依赖通知链与值继承传播的完整剖析

---

## 目录

1. [系统全景](#1-系统全景)
2. [第一层：依赖属性变更通知链](#2-第一层依赖属性变更通知链)
3. [第二层：DependentList 表达式依赖通知](#3-第二层dependentlist-表达式依赖通知)
4. [第三层：弱事件模式（WeakEventManager）](#4-第三层弱事件模式weakeventmanager)
5. [第四层：PropertyChangedEventManager 属性级分发](#5-第四层propertychangedeventmanager-属性级分发)
6. [第五层：绑定系统的通知消费（BindingExpression → ClrBindingWorker → PropertyPathWorker）](#6-第五层绑定系统的通知消费)
7. [第六层：属性值继承的树遍历传播](#7-第六层属性值继承的树遍历传播)
8. [完整时序图](#8-完整时序图)
9. [策略总结](#9-策略总结)
10. [关键数据结构](#10-关键数据结构)

---

## 1. 系统全景

WPF 的通知与监听系统不是单一机制，而是**六层嵌套的管道**，从属性值变化开始，逐层向外传播：

```
┌─────────────────────────────────────────────────────────────────┐
│  Layer 6: 属性值继承 — 树遍历传播                                │
│  TreeWalkHelper + DescendentsWalker                             │
│  "父元素属性变了，沿逻辑树通知所有子元素"                           │
├─────────────────────────────────────────────────────────────────┤
│  Layer 5: 绑定系统 — 通知消费与值传输                            │
│  BindingExpression → ClrBindingWorker → PropertyPathWorker      │
│  "源属性变了，重新计算绑定路径并传输值到目标"                       │
├─────────────────────────────────────────────────────────────────┤
│  Layer 4: PropertyChangedEventManager — 属性级弱事件分发          │
│  "哪个属性变了？只通知关注这个属性的监听器"                        │
├─────────────────────────────────────────────────────────────────┤
│  Layer 3: WeakEventManager — 通用弱事件基础设施                   │
│  "用弱引用持有监听器，防止内存泄漏"                                │
├─────────────────────────────────────────────────────────────────┤
│  Layer 2: DependentList — 表达式依赖通知                         │
│  "属性 A 变了，通知所有依赖 A 的表达式（绑定）"                    │
├─────────────────────────────────────────────────────────────────┤
│  Layer 1: 依赖属性变更通知链                                      │
│  ValidateValue → CoerceValue → PropertyChanged → DependentList  │
│  "值设置了，验证、强制、通知"                                      │
└─────────────────────────────────────────────────────────────────┘
```

**数据流总方向：**

```
SetValue()
  │
  ▼
[Layer 1] 验证 → 强制 → 存储值 → 触发 PropertyChanged 回调
  │
  ▼
[Layer 2] DependentList 通知依赖此属性的表达式
  │
  ├→ [Layer 3/4] 若源是 CLR 属性 → WeakEventManager 弱事件分发
  │     │
  │     ▼
  │   [Layer 5] BindingExpression 收到通知 → 计算路径 → 传输值到目标
  │
  ├→ [Layer 5] 若源是依赖属性 → 直接通知 BindingExpression
  │
  └→ [Layer 6] 若属性可继承 → TreeWalkHelper 遍历子树传播值
```

---

## 2. 第一层：依赖属性变更通知链

### 2.1 入口：SetValue → SetValueCommon

当代码调用 `dependencyObject.SetValue(dp, value)` 时，进入 `SetValueCommon`：

```
SetValue(dp, value)
    │
    ▼
SetValueCommon(dp, value, metadata, ...)
    │
    ├→ ① 验证值类型：IsValidType() / IsValidValue()
    │     类型不匹配 → 抛 ArgumentException
    │
    ├→ ② 处理 Expression（如果 value 是表达式类型）
    │     旧表达式存在 → 分离旧表达式（从 DependentList 中移除）
    │     新表达式存在 → 附加新表达式（加入 DependentList）
    │
    └→ ③ 调用 UpdateEffectiveValue（核心更新方法）
```

### 2.2 核心：UpdateEffectiveValue

这是整个通知链的"总调度"，包含验证、强制、存储、通知、传播五个阶段：

```
UpdateEffectiveValue(entryIndex, dp, metadata, oldEntry, ref newEntry, ...)
    │
    ├→ 【阶段1：验证】
    │   调用 ValidateValueCallback（如果注册时指定）
    │   返回 false → 抛 ArgumentException，值不被接受
    │
    ├→ 【阶段2：强制】
    │   调用 CoerceValueCallback（如果元数据中指定）
    │   输入：当前对象 + 原始值
    │   输出：强制后的值（可能被替换）
    │   例如：ProgressBar.Value 被限制在 Minimum~Maximum 之间
    │
    ├→ 【阶段3：比较与存储】
    │   比较新旧值是否真正变化
    │   如果值未变化 → 返回，不触发通知
    │   如果值变化了 → 设置 EffectiveValueEntry 到 _effectiveValues 数组
    │
    ├→ 【阶段4：通知】
    │   调用 NotifyPropertyChange(args)
    │     ├→ OnPropertyChanged(args)        ← 虚方法，派生类可重写
    │     ├→ PropertyChangedCallback(dp, args) ← 元数据中注册的回调
    │     └→ DependentList.InvalidateDependents(this, args) ← 通知表达式依赖
    │          （详见 Layer 2）
    │
    └→ 【阶段5：继承传播】
        如果属性标记了 IsInherited →
        沿视觉树/逻辑树向子元素传播新值
        （详见 Layer 6）
```

### 2.3 三层回调的调用顺序

```
                    值设置前          值设置中           值设置后
                 ┌──────────┐    ┌──────────────┐    ┌──────────────────┐
                 │ Validate  │    │   Coerce      │    │  PropertyChanged │
                 │ ValueCB   │ →  │   ValueCB     │ →  │  Callback        │
                 │           │    │               │    │                  │
                 │ 通过/拒绝  │    │ 替换值         │    │ 响应变化          │
                 │ bool 返回  │    │ object 返回    │    │ 无返回           │
                 └──────────┘    └──────────────┘    └──────────────────┘
                      ↓                  ↓                     ↓
                 抛异常=拒绝       可以修正值             触发布局/渲染/绑定
                 全局生效           实例级               实例级
                 不可覆盖           可 OverrideMetadata   可 OverrideMetadata
```

**为什么需要三层？**

| 回调 | 解决的问题 | 典型场景 |
|------|-----------|---------|
| `ValidateValueCallback` | 保证基本不变量不被破坏 | `Width >= 0`，任何派生类都不能绕过 |
| `CoerceValueCallback` | 值之间存在约束关系 | `Value` 必须在 `Minimum` 和 `Maximum` 之间；当 `Maximum` 变小时，`Value` 自动跟随缩小 |
| `PropertyChangedCallback` | 值已经生效，需要触发后续操作 | 标记 `InvalidateMeasure()` 触发重新布局；通知绑定系统源值已变 |

---

## 3. 第二层：DependentList 表达式依赖通知

### 3.1 为什么需要 DependentList？

依赖属性的值可以被**表达式**（Expression）驱动——数据绑定（BindingExpression）就是一种 Expression。当属性 A 的值变化时，所有"依赖 A 的表达式"都需要被通知。

**例如：** 一个 `TextBlock` 的 `Text` 属性通过绑定指向 `User.Name`，那么 `User.Name` 这个依赖属性上就挂了一个 DependentList，记录了"TextBlock.Text 依赖我"。

### 3.2 数据结构

```
DependencyObject 实例
    │
    ├─ _effectiveValues: EffectiveValueEntry[]   ← 存储属性值
    │
    └─ DependentListMapField → FrugalMap        ← 存储依赖关系
         │
         ├─ [dp.GlobalIndex] → DependentList    ← 每个属性一个列表
         │                          │
         │                          ├─ Dependent(DO1, dp1, expr1)
         │                          ├─ Dependent(DO2, dp2, expr2)
         │                          └─ Dependent(DO3, dp3, expr3)
         │
         └─ [dp2.GlobalIndex] → DependentList   ← 另一个属性的依赖列表
```

**Dependent 结构体（弱引用）：**

```csharp
internal struct Dependent
{
    private DependencyProperty _DP;      // 目标属性
    private WeakReference _wrDO;         // 目标对象（弱引用！）
    private WeakReference _wrEX;         // 表达式（弱引用！）
}
```

**为什么用弱引用？** 如果用强引用，当目标对象被从 UI 树移除后，源对象仍然持有对它的引用，导致无法被 GC 回收，造成内存泄漏。

### 3.3 依赖的建立与通知流程

**建立依赖（绑定附加时）：**

```
BindingExpression.Attach()
    │
    ▼
DependencyObject.UpdateSourceDependentLists(d, dp, sources, expr, add=true)
    │
    ├→ 获取源对象的 DependentListMap
    ├→ 查找/创建源属性的 DependentList
    └→ DependentList.Add(targetDO, targetDP, expression)
         添加一个 Dependent 弱引用条目
```

**触发通知（源属性变化时）：**

```
UpdateEffectiveValue()
    │
    ▼
NotifyPropertyChange(args)
    │
    ├→ OnPropertyChanged(args)           ← Layer 1 的回调
    │
    └→ DependentList.InvalidateDependents(source, args)
         │
         ├→ 创建快照：snapList = DependentList.ToArray()   ← 防止重入
         │
         └→ 遍历每个 Dependent：
              ├→ expression.OnPropertyInvalidation(source, args)  ← 通知表达式
              │
              └→ 如果表达式不转发无效化：
                   dependencyObject.InvalidateProperty(dp)        ← 直接使目标属性失效
```

**为什么创建快照？** 在通知过程中，某个监听器可能会修改 DependentList（如移除自己或添加新的依赖）。快照确保遍历的列表是固定的，不会被中途修改。

### 3.4 DependentList 通知的数据流

```
源属性 A 变化
    │
    ▼
DependentList[A] 遍历
    │
    ├→ BindingExpression1.OnPropertyInvalidation()
    │     "我的源属性变了，需要重新传输值"
    │     └→ BindingExpression.TransferValue() → 更新目标属性
    │
    ├→ BindingExpression2.OnPropertyInvalidation()
    │     "我也依赖 A，也需要更新"
    │     └→ ...
    │
    └→ BindingExpression3.OnPropertyInvalidation()
          "我依赖 A，但 A 不是我的直接源，忽略"
          └→ relevant 检查 → return
```

---

## 4. 第三层：弱事件模式（WeakEventManager）

### 4.1 为什么需要弱事件？

传统 C# 事件订阅形成强引用链：

```
事件源 ──(强引用)──→ 监听器
```

如果监听器（如 BindingExpression）的生命周期短于事件源（如 ViewModel），监听器本应被 GC 回收，但因为事件源持有它的强引用，它将永远无法被回收——**内存泄漏**。

WPF 的解决方案：**弱事件模式（Weak Event Pattern）**

```
事件源 ──(强引用)──→ WeakEventManager ──(弱引用)──→ 监听器
                                                  ↑
                                          监听器可以被 GC 回收
                                          回收后，弱引用返回 null
                                          下次分发时自动清理
```

### 4.2 WeakEventManager 核心架构

```
WeakEventManager（基类）
    │
    ├─ _table: WeakEventTable          ← 全局存储
    │     │
    │     ├─ [manager, source] → ListenerList   ← 每个事件源一个监听器列表
    │     │
    │     ├─ ReadLock / WriteLock               ← 读写锁（线程安全）
    │     │
    │     └─ ScheduleCleanup()                  ← 调度清理操作
    │
    ├─ StartListening(source)           ← 虚方法：订阅源事件
    └─ StopListening(source)            ← 虚方法：取消订阅源事件
```

### 4.3 监听器注册流程

```
ProtectedAddListener(source, listener)
    │
    ▼
AddListener(source, listener, handler)
    │
    ├→ using (Table.WriteLock)               ← 获取写锁
    │
    ├→ 查找/创建 source 对应的 ListenerList
    │     如果列表不存在 → 创建列表 + 调用 StartListening(source)
    │     （关键：第一个监听器注册时，才开始监听源事件）
    │
    ├→ PrepareForWriting(ref list)           ← 如果列表正在使用中，克隆一份
    │
    ├→ list.Add(listener) 或 list.AddHandler(handler)
    │
    └→ ScheduleCleanup()                     ← 安排清理过期条目
```

**PrepareForWriting 的意义：** 如果事件正在分发中（`BeginUse` 已调用），直接修改列表会导致遍历异常。`PrepareForWriting` 检测到列表正在使用，会克隆一份新列表供修改，原列表继续分发。

### 4.4 事件分发流程

```
源对象触发 PropertyChanged 事件
    │
    ▼
WeakEventManager.DeliverEvent(sender, args)
    │
    ├→ using (Table.ReadLock)               ← 获取读锁
    │     list = Table[manager, source]      ← 查找监听器列表
    │     list.BeginUse()                    ← 标记列表正在使用
    │
    ├→ DeliverEventToList(sender, args, list)
    │     │
    │     └→ list.DeliverEvent(sender, args, managerType)
    │           │
    │           └→ 遍历每个 Listener：
    │                ├→ target = listener.Target    ← 从 WeakReference 获取
    │                │   如果 target == null → 标记为 stale（过时），跳过
    │                │
    │                ├→ 如果 listener.HasHandler：
    │                │   handler = listener.Handler  ← 从 WeakReference 获取委托
    │                │   handler.Invoke(sender, args)
    │                │
    │                └→ 否则（IWeakEventListener 模式）：
    │                     iwel = target as IWeakEventListener
    │                     iwel.ReceiveWeakEvent(managerType, sender, args)
    │
    ├→ list.EndUse()                         ← 释放使用计数
    │
    └→ 如果发现 stale 条目 → ScheduleCleanup()
```

### 4.5 ListenerList 的线程安全：BeginUse/EndUse

```csharp
// 递增使用计数（原子操作）
public bool BeginUse()
{
    return (Interlocked.Increment(ref _users) != 1);
    // 返回 true = 有其他线程也在使用（自己不是唯一用户）
    // 返回 false = 自己是当前唯一用户
}

// 递减使用计数
public void EndUse()
{
    Interlocked.Decrement(ref _users);
}

// 修改前的安全检查
public static bool PrepareForWriting(ref ListenerList list)
{
    bool inUse = list.BeginUse();
    list.EndUse();

    if (inUse)
    {
        list = list.Clone();   // 正在使用 → 克隆一份来修改
    }

    return inUse;
}
```

**时序示例——并发修改安全：**

```
线程A（分发事件）：                    线程B（添加监听器）：
  list.BeginUse()  (_users=1)
    遍历 list[0]...                    PrepareForWriting(ref list)
    遍历 list[1]...                      → 检测到 inUse=true
    遍历 list[2]...                      → 克隆 list → newList
                                         → newList.Add(newListener)
                                         → Table[source] = newList
                                         （旧 list 不受影响）
  list.EndUse()  (_users=0)
  （后续事件分发会使用新的 list）
```

### 4.6 清理机制

**何时清理？**
- 添加监听器时调用 `ScheduleCleanup()`
- 分发事件时发现 stale 条目后调用 `ScheduleCleanup()`

**清理什么？**
- WeakReference 指向的对象已被 GC 回收的条目
- 列表为空时，调用 `StopListening(source)` 取消订阅源事件

**Purge 流程：**

```
Purge(source, data, purgeAll)
    │
    ├→ 获取该 source 的 HybridDictionary
    │
    ├→ 遍历每个属性的 ListenerList：
    │     ├→ list.Purge()：移除 Target==null 的条目
    │     └→ 如果列表为空 → 从字典中移除该属性
    │
    └→ 如果整个字典为空：
         ├→ StopListening(source)   ← 取消订阅源事件
         └→ 从 Table 中移除 source  ← 完全清理
```

---

## 5. 第四层：PropertyChangedEventManager 属性级分发

### 5.1 为什么需要属性级分发？

普通的 WeakEventManager 对一个事件源只有一个监听器列表。但 `INotifyPropertyChanged` 的 `PropertyChanged` 事件携带 `PropertyName`，大多数监听器只关心**特定属性**的变化。

如果每次任何属性变化都通知所有监听器，性能浪费巨大。`PropertyChangedEventManager` 实现了**按属性名分发**的能力。

### 5.2 存储结构

```
PropertyChangedEventManager
    │
    └─ Table[PropertyChangedEventManager, source] → HybridDictionary
         │
         ├─ String.Empty   → ListenerList   ← 监听所有属性的监听器
         ├─ "Name"         → ListenerList   ← 只监听 Name 属性的监听器
         ├─ "Age"          → ListenerList   ← 只监听 Age 属性的监听器
         └─ "<AllListeners>" → ListenerList ← 缓存：所有监听器的合并列表
```

**HybridDictionary 的智能切换：**
- 条目 < 10 个时：内部使用 `ListDictionary`（链表，内存小）
- 条目 ≥ 10 个时：自动切换到 `Hashtable`（哈希表，查找快）

### 5.3 OnPropertyChanged 分发策略

```
源对象触发 PropertyChanged 事件
    │
    ▼
PropertyChangedEventManager.OnPropertyChanged(sender, args)
    │
    ├→ using (ReadLock)  获取 source 的 HybridDictionary
    │
    ├→ 【策略1：特定属性变更】args.PropertyName != ""
    │     │
    │     ├→ listeners = dict["Name"]        ← 该属性的监听器
    │     ├→ genericListeners = dict[""]     ← 监听所有属性的监听器
    │     │
    │     ├→ 如果两者都存在 → 合并为一个临时列表
    │     │   list = new ListenerList(listeners.Count + genericListeners.Count)
    │     │   依次添加两种监听器
    │     │
    │     └→ 如果只有一种 → 直接使用该列表
    │
    ├→ 【策略2：所有属性变更】args.PropertyName == ""
    │     │
    │     ├→ 查找 dict["<AllListeners>"]    ← 缓存的合并列表
    │     │
    │     ├→ 如果缓存不存在 → 遍历字典所有值，合并为一个列表
    │     │   _proposedAllListenersList = list    ← 暂存
    │     │
    │     └→ 如果缓存存在 → 直接使用
    │
    ├→ list.BeginUse()
    │
    ├→ DeliverEventToList(sender, args, list)   ← 委托给基类分发
    │
    ├→ list.EndUse()
    │
    └→ 【缓存提交】如果使用了 _proposedAllListenersList
         using (WriteLock)
           dict["<AllListeners>"] = list    ← 保存缓存，下次直接使用
```

**性能优化的关键思想：**
1. **只通知关心的监听器**：监听 "Name" 的不会收到 "Age" 的通知
2. **合并列表缓存**：`PropertyName==""` 时避免每次遍历所有字典值
3. **缓存失效**：添加/移除监听器时，删除 `<AllListeners>` 缓存，下次重新计算

---

## 6. 第五层：绑定系统的通知消费

### 6.1 三层架构

```
BindingExpression（管理者）
    │  管理绑定生命周期、值传输、验证
    │
    └→ ClrBindingWorker（桥梁）
         │  处理数据转换、错误、异步
         │  桥接 BindingExpression 和 PropertyPathWorker
         │
         └→ PropertyPathWorker（路径引擎）
              │  解析 "A.B.C" 路径
              │  在每个节点建立监听
              │  节点变化时重新计算路径
```

### 6.2 两种通知路径

WPF 绑定有两种源属性类型，对应两种通知路径：

**路径A：源是依赖属性（DependencyProperty）**

```
源 DP 变化
    │
    ▼
[Layer 2] DependentList 通知 BindingExpression
    │
    ▼
BindingExpression.OnPropertyInvalidation()
    │
    ├→ 检查相关性（这个变更是否与我的绑定有关？）
    │
    └→ HandlePropertyInvalidation()
         │
         ├→ 如果是 DataContext 变化 → OnDataContextChanged()
         ├→ 如果是 CollectionViewSource 变化 → Activate()
         ├→ 如果是 Language 变化 → InvalidateCulture() + TransferValue()
         │
         └→ Worker.OnSourceInvalidation(d, dp, isASubPropertyChange)
```

**路径B：源是 CLR 属性（INotifyPropertyChanged）**

```
源 CLR 属性变化
    │
    ▼
[Layer 4] PropertyChangedEventManager.OnPropertyChanged()
    │
    ▼
PropertyPathWorker.OnPropertyChanged(sender, e)
    │
    ▼
ClrBindingWorker.OnSourcePropertyChanged(o, propName)
    │
    ├→ level = PW.LevelForPropertyChange(o, propName)
    │   确定变更发生在路径的哪一层
    │
    ├→ 如果在 UI 线程 → PW.OnPropertyChangedAtLevel(level)
    │
    └→ 如果跨线程 → Engine.Marshal() 调度到 UI 线程
```

### 6.3 PropertyPathWorker 的路径监听机制

这是 WPF 绑定系统最精巧的部分——**在路径的每一层都建立独立的监听**。

**路径 `"Customer.Address.Street"` 的监听结构：**

```
层级 0: rootItem (ViewModel)
    │  监听: ViewModel.PropertyChanged
    │  关注: "Customer" 属性
    │
层级 1: Customer 对象
    │  监听: Customer.PropertyChanged
    │  关注: "Address" 属性
    │
层级 2: Address 对象
    │  监听: Address.PropertyChanged
    │  关注: "Street" 属性
    │
层级 3: Street 值（最终值）
```

**SourceValueState 数组跟踪每个节点的状态：**

```csharp
struct SourceValueState
{
    public ICollectionView collectionView;   // 集合视图（如果是集合）
    public object item;                       // 该层级的对象实例
    public object info;                       // PropertyInfo / PropertyDescriptor / DP
    public Type type;                         // 值类型
    public object[] args;                     // 索引器参数
}
```

### 6.4 中间对象替换——ReplaceItem 核心逻辑

当路径中间的对象被替换时（如 `Customer` 属性指向了新对象），需要：
1. **取消**对旧对象子属性的监听
2. **重新**订阅新对象的子属性

```
ReplaceItem(k, newO, parent)
    │
    ├→ 【取消旧监听】
    │   oldO = _arySVS[k].item
    │   ├→ 如果 oldO 是 INotifyPropertyChanged：
    │   │   PropertyChangedEventManager.RemoveHandler(oldPC, OnPropertyChanged, propertyName)
    │   ├→ 如果 oldO 是 DependencyProperty 源：
    │   │   _dependencySourcesChanged = true  （标记依赖源变化）
    │   └→ 如果 oldO 是 PropertyDescriptor 源：
    │       ValueChangedEventManager.RemoveHandler(oldO, OnValueChanged, oldPD)
    │
    ├→ 更新 _arySVS[k] 的状态
    │
    └→ 【建立新监听】
        newO = 新对象
        ├→ 如果 newO 是 INotifyPropertyChanged：
        │   PropertyChangedEventManager.AddHandler(newPC, OnPropertyChanged, propertyName)
        ├→ 如果 newO 是 DependencyProperty 源：
        │   _dependencySourcesChanged = true
        └→ 如果 newO 是 PropertyDescriptor 源：
            ValueChangedEventManager.AddHandler(newO, OnValueChanged, newPD)
```

### 6.5 属性变更后的值传输流程

```
PropertyPathWorker.OnPropertyChangedAtLevel(level)
    │
    ▼
UpdateSourceValueState(level, null)
    │
    ├→ 从 level+1 开始，逐层重新计算路径
    │   for (k = level+1; k < _arySVS.Length; ++k)
    │     ├→ rawValue = RawValue(k-1)       ← 获取上一层的新值
    │     ├→ ReplaceItem(k, rawValue, ...)   ← 替换当前层并重新建立监听
    │     └→ 检查 CollectionView 变化
    │
    └→ _host.NewValueAvailable(_dependencySourcesChanged, suppressTransfer, isASubPropertyChange)
         │
         ▼
       ClrBindingWorker.NewValueAvailable(...)
         │
         ├→ ReplaceDependencySources()    ← 如果依赖源变化，更新 DependentList
         │
         └→ parent.ScheduleTransfer(isASubPropertyChange)
              │
              ▼
            BindingExpression.TransferValue(...)
              │
              ├→ 获取原始值：Worker.RawValue()
              ├→ 应用 IValueConverter 转换
              ├→ 类型转换（targetType 匹配）
              ├→ 验证（ValidationRule）
              ├→ ChangeValue(value, true)    ← 更新内部值
              ├→ Invalidate(isASubPropertyChange)  ← 标记目标依赖属性无效
              └→ OnTargetUpdated()           ← 触发 TargetUpdated 事件
```

---

## 7. 第六层：属性值继承的树遍历传播

### 7.1 哪些属性会继承？

在元数据中标记了 `FrameworkPropertyMetadataOptions.Inherits` 的属性会沿逻辑树自动传播。最典型的例子是 `DataContext`：

```csharp
public static readonly DependencyProperty DataContextProperty =
    DependencyProperty.Register(
        "DataContext", typeof(object), typeof(FrameworkElement),
        new FrameworkPropertyMetadata(null,
            FrameworkPropertyMetadataOptions.Inherits,    // 可继承！
            new PropertyChangedCallback(OnDataContextChanged)));
```

### 7.2 继承触发时机

```
UpdateEffectiveValue()
    │
    ├→ 属性值已更新，且属性标记了 IsInherited
    │
    └→ TreeWalkHelper.InvalidateOnInheritablePropertyChange(fe, fce, info, skipStartNode)
```

### 7.3 树遍历传播流程

```
TreeWalkHelper.InvalidateOnInheritablePropertyChange(fe, fce, info, skipStartNode)
    │
    ├→ 检查当前节点是否有子节点
    │
    ├→ 【有子节点】创建 DescendentsWalker
    │   new DescendentsWalker<InheritablePropertyChangeInfo>(
    │       TreeWalkPriority.LogicalTree,   ← 逻辑树优先
    │       InheritablePropertyChangeDelegate,
    │       info)
    │
    │   walker.StartWalk(d, skipStartNode)
    │     │
    │     ├→ 如果不跳过起始节点 → 调用回调处理起始节点
    │     │
    │     └→ IterateChildren(startNode)    ← 递归遍历子树
    │          │
    │          ├→ WalkFrameworkElementLogicalThenVisualChildren(fe)
    │          │     先遍历逻辑子节点，再遍历视觉子节点
    │          │
    │          └→ 对每个子节点调用 OnInheritablePropertyChanged()
    │
    └→ 【无子节点（叶节点）】直接调用
        OnInheritablePropertyChanged(fo.DO, info, visitedViaVisualTree)
```

### 7.4 OnInheritablePropertyChanged 的处理

```
OnInheritablePropertyChanged(dependencyObject, info, visitedViaVisualTree)
    │
    ├→ 检查 InheritanceBehavior：是否跳过继承
    │   SkipNow → 不继承此属性，也不向子节点传播
    │   SkipNext → 继承此属性，但不向子节点传播
    │
    ├→ 获取属性元数据，确认 IsInherited == true
    │
    ├→ 计算新值：从父元素获取继承值
    │   BaseValueSourceInternal = Inherited
    │
    └→ 调用 UpdateEffectiveValue 更新子元素的属性值
         （触发 PropertyChanged 回调 → 绑定系统更新 → UI 更新）
```

### 7.5 DataContext 变更的完整传播链

```
Window.DataContext = myViewModel
    │
    ▼
[Layer 1] UpdateEffectiveValue → PropertyChanged 回调
    │
    ▼
[Layer 6] TreeWalkHelper 遍历逻辑树
    │
    ├→ StackPanel (子元素)
    │     ├→ 更新 StackPanel.DataContext = myViewModel (Inherited)
    │     ├→ StackPanel 上的 BindingExpression 收到通知
    │     │   → AttachToContext() → 重新绑定到新的 DataContext
    │     └→ 继续遍历 StackPanel 的子元素...
    │
    ├→ Grid (子元素)
    │     ├→ 更新 Grid.DataContext = myViewModel (Inherited)
    │     └→ ...
    │
    └→ Button (子元素)
          ├→ 更新 Button.DataContext = myViewModel (Inherited)
          └→ Button 上的 {Binding Path=Name} 重新求值
               → BindingExpression.TransferValue()
               → Button.Content = myViewModel.Name
```

### 7.6 树结构变化时的继承更新

当元素被添加到/从逻辑树中移除时，也需要更新继承属性：

```
TreeWalkHelper.InvalidateOnTreeChange(fe, fce, parent, isAddOperation)
    │
    ├→ 如果是添加操作 → fe.SetShouldLookupImplicitStyles()
    │
    ├→ 更新样式属性：fe.UpdateStyleProperty()
    │
    ├→ 创建 DescendentsWalker 遍历子树
    │   PrePostDescendentsWalker<TreeChangeInfo>(
    │       TreeWalkPriority.LogicalTree,
    │       TreeChangeDelegate,      ← 前序回调（进入节点时）
    │       TreeChangePostDelegate,  ← 后序回调（离开节点时）
    │       parentInfo)
    │
    └→ 前序回调：InvalidateTreeDependentProperties()
         遍历父级的 InheritableProperties 列表
         对每个可继承属性，在当前节点重新求值

    后序回调：弹出 InheritableProperties 栈
         （维护继承上下文的栈结构）
```

---

## 8. 完整时序图

### 8.1 依赖属性变更的完整通知时序

```
用户代码                        DependencyObject         DependentList          WeakEventMgr        BindingExpr         Target DP
   │                                │                       │                     │                   │                  │
   │  SetValue(dp, value)           │                       │                     │                   │                  │
   │──────────────────────────────→│                       │                     │                   │                  │
   │                                │                       │                     │                   │                  │
   │                                │ ValidateValueCallback │                     │                   │                  │
   │                                │────┐                  │                     │                   │                  │
   │                                │←───┘ (通过/拒绝)      │                     │                   │                  │
   │                                │                       │                     │                   │                  │
   │                                │ CoerceValueCallback   │                     │                   │                  │
   │                                │────┐                  │                     │                   │                  │
   │                                │←───┘ (修正后的值)     │                     │                   │                  │
   │                                │                       │                     │                   │                  │
   │                                │ 比较新旧值             │                     │                   │                  │
   │                                │ 存储到 _effectiveValues│                    │                   │                  │
   │                                │                       │                     │                   │                  │
   │                                │ PropertyChangedCallback│                    │                   │                  │
   │                                │────┐                  │                     │                   │                  │
   │                                │←───┘ (触发布局/渲染)  │                     │                   │                  │
   │                                │                       │                     │                   │                  │
   │                                │ InvalidateDependents() │                    │                   │                  │
   │                                │──────────────────────→│                     │                   │                  │
   │                                │                       │                     │                   │                  │
   │                                │                       │ expr.OnPropertyInvalidation()              │                  │
   │                                │                       │────────────────────────────────────────→│                  │
   │                                │                       │                     │                   │                  │
   │                                │                       │                     │                   │ TransferValue()  │
   │                                │                       │                     │                   │────┐             │
   │                                │                       │                     │                   │←───┘             │
   │                                │                       │                     │                   │                  │
   │                                │                       │                     │                   │ SetValue(targetDP)│
   │                                │                       │                     │                   │─────────────────→│
   │                                │                       │                     │                   │                  │
   │                                │                       │                     │                   │                  │ UI 更新
```

### 8.2 CLR 属性变更的弱事件通知时序

```
ViewModel                  PropertyChangedEventManager     ClrBindingWorker    PropertyPathWorker   BindingExpression
   │                              │                            │                     │                   │
   │  set_Name("NewValue")        │                            │                     │                   │
   │────┐                         │                            │                     │                   │
   │←───┘                         │                            │                     │                   │
   │                               │                            │                     │                   │
   │  PropertyChanged 事件         │                            │                     │                   │
   │──────────────────────────────→│                            │                     │                   │
   │                               │                            │                     │                   │
   │                               │ OnPropertyChanged()       │                     │                   │
   │                               │────┐                       │                     │                   │
   │                               │    │ 查找 "Name" 的        │                     │                   │
   │                               │    │ ListenerList          │                     │                   │
   │                               │    │ 合并 genericListeners  │                     │                   │
   │                               │←───┘                       │                     │                   │
   │                               │                            │                     │                   │
   │                               │ DeliverEventToList()      │                     │                   │
   │                               │────┐                       │                     │                   │
   │                               │    │ 遍历 Listener 列表    │                     │                   │
   │                               │    │ ReceiveWeakEvent()    │                     │                   │
   │                               │←───┘                       │                     │                   │
   │                               │                            │                     │                   │
   │                               │   OnSourcePropertyChanged()│                     │                   │
   │                               │──────────────────────────→│                     │                   │
   │                               │                            │                     │                   │
   │                               │                            │ LevelForPropertyChange()               │
   │                               │                            │───────────────────→│                   │
   │                               │                            │   返回 level=0     │                   │
   │                               │                            │←───────────────────│                   │
   │                               │                            │                     │                   │
   │                               │                            │ OnPropertyChangedAtLevel(0)             │
   │                               │                            │───────────────────→│                   │
   │                               │                            │                     │                   │
   │                               │                            │   UpdateSourceValueState()             │
   │                               │                            │   ReplaceItem()     │                   │
   │                               │                            │   重新计算路径      │                   │
   │                               │                            │                     │                   │
   │                               │                            │   NewValueAvailable()│                  │
   │                               │                            │──────────────────────────────────────→│
   │                               │                            │                     │                   │
   │                               │                            │                     │   ScheduleTransfer()
   │                               │                            │                     │   TransferValue()
   │                               │                            │                     │   更新目标 DP
```

### 8.3 属性值继承传播时序

```
Window                   TreeWalkHelper          DescendentsWalker       StackPanel           Button
   │                          │                        │                     │                    │
   │ DataContext = vm         │                        │                     │                    │
   │────┐                     │                        │                     │                    │
   │←───┘                     │                        │                     │                    │
   │                          │                        │                     │                    │
   │ UpdateEffectiveValue     │                        │                     │                    │
   │ PropertyChanged 回调     │                        │                     │                    │
   │                          │                        │                     │                    │
   │ InvalidateOnInheritablePropertyChange()           │                     │                    │
   │─────────────────────────→│                        │                     │                    │
   │                          │                        │                     │                    │
   │                          │ new DescendentsWalker  │                     │                    │
   │                          │───────────────────────→│                     │                    │
   │                          │                        │                     │                    │
   │                          │                        │ StartWalk(Window)   │                    │
   │                          │                        │────┐                │                    │
   │                          │                        │    │ IterateChildren│                    │
   │                          │                        │←───┘                │                    │
   │                          │                        │                     │                    │
   │                          │                        │ OnInheritablePropertyChanged()             │
   │                          │                        │────────────────────→│                    │
   │                          │                        │                     │                    │
   │                          │                        │                     │ DataContext = vm   │
   │                          │                        │                     │ (Inherited)        │
   │                          │                        │                     │                    │
   │                          │                        │                     │ Binding 重新绑定    │
   │                          │                        │                     │────┐               │
   │                          │                        │                     │←───┘               │
   │                          │                        │                     │                    │
   │                          │                        │ IterateChildren(StackPanel)               │
   │                          │                        │─────────────────────────────────────────→│
   │                          │                        │                     │                    │
   │                          │                        │                     │  OnInheritablePropertyChanged()
   │                          │                        │                     │  DataContext = vm  │
   │                          │                        │                     │  (Inherited)       │
   │                          │                        │                     │                    │
   │                          │                        │                     │  Binding 重新绑定    │
   │                          │                        │                     │  Button.Content     │
   │                          │                        │                     │  = vm.Name         │
```

---

## 9. 策略总结

### 9.1 内存安全策略

| 策略 | 实现位置 | 解决的问题 |
|------|---------|-----------|
| **弱引用监听器** | DependentList.Dependent、ListenerList.Listener | 防止事件源强引用监听器导致内存泄漏 |
| **ConditionalWeakTable** | ListenerList._cwt | 处理委托模式下的处理程序生命周期，与目标对象绑定 |
| **惰性清理** | ScheduleCleanup + Purge | 不在每次事件分发时清理，而是延迟到下次调度 |
| **快照遍历** | DependentList.InvalidateDependents → ToArray() | 防止遍历时列表被修改导致异常 |
| **写时复制** | ListenerList.PrepareForWriting → Clone() | 分发中的列表不可修改，修改操作在克隆副本上进行 |

### 9.2 性能优化策略

| 策略 | 实现位置 | 优化效果 |
|------|---------|---------|
| **属性级分发** | PropertyChangedEventManager | 只通知关注特定属性的监听器，避免无效通知 |
| **合并列表缓存** | AllListenersKey / _proposedAllListenersList | `PropertyName==""` 时避免每次遍历字典 |
| **HybridDictionary** | PropertyChangedEventManager | 少量条目用链表，大量条目自动切换哈希表 |
| **FrugalMap / FrugalList** | DependentListMap、ListenerList | 1/3/6 个元素时用紧凑数组，>6 时才用普通数组 |
| **逻辑树优先遍历** | DescendentsWalker | 属性继承沿逻辑树传播，逻辑树通常比视觉树更小 |
| **首监听器触发订阅** | StartListening/StopListening | 没有监听器时不订阅源事件，减少开销 |
| **路径层级快速定位** | LevelForPropertyChange | O(n) 查找变更在路径中的位置，n 通常很小（1-3） |

### 9.3 线程安全策略

| 策略 | 实现位置 | 保障 |
|------|---------|------|
| **读写锁** | WeakEventTable.ReadLock / WriteLock | 多线程可并发读，写操作互斥 |
| **原子计数器** | ListenerList._users (Interlocked) | BeginUse/EndUse 无锁线程安全 |
| **Dispatcher 调度** | ClrBindingWorker.OnSourcePropertyChanged | 跨线程通知自动调度到 UI 线程 |
| **VerifyAccess** | DependencyObject.SetValue/GetValue | 确保在正确的 Dispatcher 线程上操作 |

### 9.4 可靠性策略

| 策略 | 实现位置 | 保障 |
|------|---------|------|
| **异常隔离** | DependentList.InvalidateDependents | 表达式通知异常不阻止其他依赖项的通知 |
| **相关性过滤** | BindingExpression.OnPropertyInvalidation | 忽略与当前绑定无关的属性变更通知 |
| **去重遍历** | DescendentsWalker.VisitNode | 视觉树和逻辑树路径不同时，避免重复处理同一节点 |
| **递归深度限制** | ContextLayoutManager.s_LayoutRecursionLimit | 防止树遍历无限递归 |

---

## 10. 关键数据结构

### 10.1 存储结构总览

```
┌─────────────────────────────────────────────────────────────────────┐
│  DependencyObject                                                    │
│                                                                     │
│  _effectiveValues: EffectiveValueEntry[]                            │
│    ├─ [0] { PropertyIndex=5,  Value=..., Source=Local }            │
│    ├─ [1] { PropertyIndex=12, Value=..., Source=Style }            │
│    └─ [2] { PropertyIndex=28, Value=..., Source=Inherited }        │
│    查找方式：二分搜索（按 PropertyIndex 排序）                        │
│                                                                     │
│  DependentListMapField → FrugalMap                                  │
│    ├─ [5]  → DependentList  ← 属性5的依赖列表                       │
│    │            ├─ Dependent(WeakRef→DO1, DP1, WeakRef→Expr1)      │
│    │            └─ Dependent(WeakRef→DO2, DP2, WeakRef→Expr2)      │
│    └─ [12] → DependentList  ← 属性12的依赖列表                      │
│                 └─ Dependent(WeakRef→DO3, DP3, WeakRef→Expr3)      │
└─────────────────────────────────────────────────────────────────────┘

┌─────────────────────────────────────────────────────────────────────┐
│  WeakEventTable (全局)                                               │
│                                                                     │
│  [PropertyChangedEventManager, source1] → HybridDictionary          │
│    ├─ "Name"   → ListenerList<PropertyChangedEventArgs>            │
│    │              ├─ Listener(WeakRef→target1, WeakRef→handler1)    │
│    │              └─ Listener(WeakRef→target2, null)                │
│    ├─ "Age"    → ListenerList<PropertyChangedEventArgs>            │
│    └─ ""       → ListenerList  ← 通用监听器                         │
│                                                                     │
│  [PropertyChangedEventManager, source2] → HybridDictionary          │
│    └─ ...                                                           │
└─────────────────────────────────────────────────────────────────────┘

┌─────────────────────────────────────────────────────────────────────┐
│  PropertyPathWorker                                                  │
│                                                                     │
│  _arySVS: SourceValueState[]                                        │
│    ├─ [0] { item=ViewModel,    info=PropertyInfo "Customer" }      │
│    ├─ [1] { item=Customer,     info=PropertyInfo "Address" }       │
│    └─ [2] { item=Address,      info=PropertyInfo "Street" }        │
│                                                                     │
│  每层独立监听：                                                       │
│    [0] PropertyChangedEventManager.AddHandler(ViewModel, "Customer") │
│    [1] PropertyChangedEventManager.AddHandler(Customer, "Address")   │
│    [2] PropertyChangedEventManager.AddHandler(Address, "Street")     │
└─────────────────────────────────────────────────────────────────────┘
```

### 10.2 EffectiveValueEntry 值层次

```
EffectiveValueEntry
    │
    ├─ _propertyIndex: short          ← DependencyProperty.GlobalIndex
    ├─ _source: FullValueSource       ← 值来源 + 修饰符标志
    │     低12位: BaseValueSourceInternal (Default/Inherited/.../Local)
    │     高4位:  Modifiers (IsExpression | IsAnimated | IsCoerced)
    │
    └─ _value: object
          │
          ├─ 无修饰符 → 直接是属性值
          │
          └─ 有修饰符 → ModifiedValue 实例
               ├─ _baseValue       ← 基础值（Local/Style/Inherited 等）
               ├─ _expressionValue ← 表达式值（Binding 计算结果）
               ├─ _animatedValue   ← 动画值
               └─ _coercedValue    ← 强制值
               解析优先级：Coerced > Animated > Expression > Base
```

---

## 核心设计思想总结

WPF 通知与监听系统的设计可以归纳为三个核心思想：

**1. 分层解耦——每层只做一件事**

| 层 | 职责 | 不关心 |
|----|------|--------|
| 依赖属性通知链 | 验证值、强制值、存储值、触发回调 | 值传给谁、怎么传 |
| DependentList | 维护依赖关系并通知表达式 | 表达式收到通知后做什么 |
| WeakEventManager | 用弱引用安全地管理监听器 | 监听器是什么类型 |
| PropertyChangedEventManager | 按属性名精准分发 | 监听器如何处理事件 |
| 绑定系统 | 路径解析、值转换、传输 | 事件如何到达 |
| 树遍历 | 沿逻辑树传播继承值 | 绑定如何消费新值 |

**2. 弱引用贯穿——从源头解决内存泄漏**

每一个"长期对象持有短期对象引用"的场景都使用了弱引用：
- DependentList 中 `Dependent._wrDO` 和 `_wrEX` 是弱引用
- ListenerList 中 `Listener._target` 和 `_handler` 是弱引用
- 结果：短期对象（BindingExpression、监听器）可以被 GC 正常回收

**3. 惰性清理——不阻塞主路径**

清理操作（Purge）从不阻塞事件分发的主路径：
- 发现 stale 条目时只调用 `ScheduleCleanup()`，不立即清理
- 清理操作被调度到稍后执行
- 写时复制确保分发中的列表不受清理影响
