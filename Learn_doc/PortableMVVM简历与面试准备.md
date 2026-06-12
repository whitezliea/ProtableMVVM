# PortableMVVM 简历与面试准备文档

## 1. 项目一句话定位

这是一个面向 Tizen 电视等资源受限终端的轻量级 MVVM 与事件中介框架。它没有照搬 WPF 的完整依赖属性、自动双向绑定和路由事件体系，而是围绕电视端“输入固定、页面状态驱动、资源有限”的特点，保留 MVVM 最核心的状态通知和模块解耦能力。

简历里可以这样写：

> 参与设计并维护面向 Tizen TV 资源受限场景的轻量级 MVVM 框架，基于 `INotifyPropertyChanged` 思想实现 ViewModel 到 View 的单向数据传播，提供手动绑定、集合变更通知和全局 EventMediator 发布订阅机制，在避免 WPF 重型依赖属性/双向绑定开销的同时，实现页面状态更新、模块解耦和事件异常隔离。

更偏架构表达：

> 设计裁剪版 MVVM + EventMediator 架构，将 UI 刷新路径抽象为 “ViewModel 属性变更 -> PropertyChanged -> BindData 回调 / EventMediator 分发 -> View 或集合更新”，适配电视遥控器输入模型，减少运行时反射、绑定追踪和 UI 树路由等额外成本，提升低性能设备上的可控性与可维护性。

## 2. 背景：为什么不是直接使用 WPF 那套

WPF 是桌面端完整 UI 框架，核心能力包括依赖属性、BindingExpression、WeakEventManager、ObservableCollection、CollectionView、路由事件、样式、模板、触发器、视觉树和逻辑树。它解决的是复杂桌面 UI 的声明式开发问题。

这个项目的场景不同：

- 平台是 Tizen 电视，CPU、内存、GC 压力都更敏感。
- 输入方式主要是遥控器方向键、确认键、返回键，复杂文本输入和表单回写较少。
- 页面交互通常是“按键 -> 业务状态改变 -> ViewModel 改变 -> View 刷新”，而不是桌面端大量控件自动双向同步。
- 业务模块之间需要通知，例如登录状态、播放状态、数据刷新、页面切换，但不一定存在 WPF 那种复杂 UI 元素树事件传播。

所以这个框架的核心思路不是“复刻 WPF”，而是“提取 WPF/MVVM 的核心思想，然后为电视端裁剪”：

- 保留属性变更通知。
- 保留 ViewModel 与 View 解耦。
- 保留集合变化通知。
- 保留跨模块事件解耦。
- 放弃或延后依赖属性、完整双向绑定、属性值优先级、样式系统、路由事件、弱事件管理器等重型机制。

## 3. 整体架构

项目可以拆成四个模块：

```text
Core
  ModelBase
  INotifyPropertyChanged
  PropertyChangedEventArgs
  ILogger / ConsoleLogger

Binding
  BindData

Collection
  DataCollectionBase

EventMediator
  EventMediator
```

核心数据流：

```text
用户按键 / 业务请求
        |
        v
ViewModel 属性变化
        |
        v
ModelBase.SetProperty 触发 PropertyChanged
        |
        +--> BindData 根据属性名找到 propertyType，回调 View 更新控件
        |
        +--> EventMediator 发布跨模块事件
                    |
                    v
              DataCollectionBase 更新列表并触发 CollectionChanged
```

这条链路对应 `Program.cs` 里的综合 Demo：

```text
UserViewModel.Name/Age 改变
  -> PropertyChanged
  -> EventMediator.Trigger("DataRefresh")
  -> 订阅者更新 DataCollectionBase
  -> CollectionChanged 通知 UI/日志层
```

面试时可以强调：这个框架把 UI 更新拆成了三个层次：

- 对象内部状态变化：`ModelBase` 负责。
- View 与 ViewModel 的绑定映射：`BindData` 负责。
- 模块之间的横向通信：`EventMediator` 负责。

这比在 View 里到处直接调用业务对象更清晰，也比引入完整 WPF 绑定引擎更轻。

## 4. Core：ModelBase 的设计思想

`ModelBase` 是所有 ViewModel 的基类，核心方法是：

```csharp
protected bool SetProperty<T>(ref T field, T value, string? propertyName = null)
```

它做了三件事：

1. 判断值是否真的变化。
2. 更新后备字段。
3. 触发 `PropertyChanged` 事件。

设计价值：

- 统一 ViewModel 属性写法，避免每个属性手写通知代码。
- 用 `[CallerMemberName]` 自动获得属性名，降低字符串写错风险。
- 基本类型相等时不触发通知，减少无意义刷新。
- 支持 `RaiseProperyChanged(propertyName, parameter)` 手动通知，适合状态刷新、组合属性刷新、附加参数传递。

与 WPF 的对比：

| 维度 | PortableMVVM | WPF |
| --- | --- | --- |
| 属性模型 | 普通 CLR 属性 + `SetProperty` | `DependencyProperty` |
| 值存储 | 每个对象自己的字段 | 依赖属性系统统一存储和解析 |
| 通知 | `PropertyChanged` 事件 | 属性元数据、回调、绑定表达式通知 |
| 值来源 | 单一来源 | 本地值、样式、模板、动画、继承等多层优先级 |
| 适用场景 | 轻量状态驱动 UI | 复杂声明式桌面 UI |

可以这样向面试官解释：

> 我们没有实现 WPF 的依赖属性系统，因为电视端页面状态来源相对简单，不需要样式、动画、模板、继承等多层值优先级。我们只保留最关键的“属性变化可被观察”能力，这样 ViewModel 仍然清晰，但运行时对象更轻，调试链路也更短。

## 5. Binding：为什么是单向手动绑定

`BindData` 的职责是维护：

```text
int propertyType -> ViewModel 属性名
```

当 ViewModel 的某个属性变化时，`BindData` 会：

1. 收到 `PropertyChanged`。
2. 根据属性名反查 `propertyType`。
3. 通过反射拿到 `PropertyInfo`。
4. 执行 View 侧注册的回调。

这相当于一个非常轻量的绑定系统。

为什么不用完整双向绑定？

- 电视端主要输入是遥控器按键，用户操作通常不是直接编辑控件值，而是触发明确的命令。
- View 到 ViewModel 的路径可以通过按键事件、命令处理、页面控制器显式调用完成。
- 双向绑定需要监听 View 端值变化，还要处理转换、验证、更新时机、循环通知等问题，复杂度和运行时成本都更高。
- 单向绑定让数据流更可控：ViewModel 是状态源，View 只负责显示。

可以这样表达设计取舍：

> 在 PC 表单类应用里，双向绑定很有价值，因为用户会频繁编辑 TextBox、ComboBox 等控件。但在电视端，绝大多数交互来自遥控器方向键和确认键，View 的变化本质上是业务命令的结果。我们选择 ViewModel -> View 的单向传播，把 View -> ViewModel 收敛到显式事件处理里，避免了双向绑定带来的循环更新、额外监听和内存占用。

`propertyType` 的意义：

- 可以把 View 层控件属性抽象成整数枚举，避免直接依赖具体属性名。
- 对 View 来说，收到的是“哪个控件属性类型需要刷新”，而不是必须理解 ViewModel 的内部结构。
- 有一点类似 WPF `DependencyProperty` 的全局标识思想，但这里是简化版，只用于绑定映射。

需要主动说明的不足：

- 当前实现每次变化都通过反射取 `PropertyInfo`，高频属性可以缓存。
- `BindData` 持有 ViewModel 事件订阅，忘记 `Dispose` 可能造成内存泄漏。
- 一个 `BindData` 实例主要绑定一个 ViewModel，不适合复杂多源绑定。
- `GetBindSrcProperty` 当前默认值设计不严谨，未命中时应该返回 `-1` 或明确失败状态。

面试里承认这些不足，反而会显得你理解真实工程：

> 这是一个面向场景裁剪的实现，不是通用绑定引擎。生产增强方向包括缓存反射结果、引入弱事件、补充绑定模式和 converter，但这些都需要根据平台资源和业务复杂度逐步加入。

## 6. Collection：DataCollectionBase 的价值

`DataCollectionBase` 是一个轻量可观察集合：

- 内部用 `List<object>` 存储数据。
- 提供 `CollectionChanged` 事件。
- 支持 `InsertModel`、`RemoveModel`、`MoveModel` 通知。
- 部分操作支持静默模式，避免每次数据变化都刷新 UI。

为什么不用 `ObservableCollection<T>`？

从思想上看，`DataCollectionBase` 是在实现类似 `ObservableCollection` 的能力，但更贴近业务框架：

- 可以和项目自定义 `ModelBase`、日志、事件链路整合。
- 可以控制哪些操作通知、哪些操作静默。
- 在电视列表场景中，初始加载、分页追加、焦点移动、动画删除可能需要更细粒度控制。

适合这样讲：

> 电视端列表刷新通常不是简单的数据结构变化，还会牵涉焦点、动画和页面性能。我们提供集合变更通知，但允许静默更新，目的是让业务可以批量准备数据，再用一次明确通知驱动 UI 刷新，减少频繁重绘。

需要注意的边界：

- 当前 `AddModel` 和 `ClearAll` 不触发集合通知。如果这是设计，应命名成 `AddModelSilent` / `ClearSilent` 更清楚；如果不是设计，则应补齐通知。
- `List<object>` 缺少类型安全，可以演进为 `DataCollectionBase<T>`。
- 没有 `Reset`、`AddRange` 等批量通知语义。
- 没有监听集合项内部属性变化。

## 7. EventMediator：事件中介框架的设计思想

`EventMediator` 是全局静态事件总线，核心 API：

```csharp
EventMediator.On(eventName, handler);
EventMediator.Trigger(eventName, parameter);
EventMediator.Remove(eventName, handler);
```

它解决的问题是：模块之间不直接互相引用。

例如：

```text
登录模块完成登录
  -> Trigger("UserLogin")
  -> 首页刷新用户信息
  -> 播放模块刷新会员权益
  -> 推荐模块重新拉取数据
```

如果没有事件中介，登录模块可能要引用首页、播放模块、推荐模块，依赖关系会迅速变乱。EventMediator 把它改成发布订阅：

```text
发布者只知道事件名
订阅者只关心自己感兴趣的事件
双方不直接依赖
```

这个实现里比较有价值的点：

- 支持多个订阅者。
- 支持按事件名移除。
- 支持命名空间隔离，避免不同模块使用同名事件互相干扰。
- 触发事件时对每个订阅者单独 `try/catch`，一个订阅者异常不会阻断其他订阅者。

可以这样向面试官解释异常隔离：

> EventMediator 面向的是跨模块通知。一个模块的事件处理失败，不应该让整个事件链中断。例如数据刷新事件有三个订阅者，推荐模块失败不应该影响用户信息模块和页面状态模块。因此 Trigger 时遍历 invocation list，对每个 handler 单独捕获异常。

与 WPF 路由事件的区别：

| 维度 | EventMediator | WPF RoutedEvent |
| --- | --- | --- |
| 传播模型 | 扁平发布订阅 | 沿视觉树/逻辑树冒泡、隧道、直接传播 |
| 适合场景 | 跨模块业务事件 | 组合式 UI 控件事件 |
| 依赖结构 | 不要求 UI 树 | 依赖 UI 元素树 |
| 复杂度 | 低 | 高 |
| 典型事件 | 登录、刷新、播放状态、页面切换 | MouseDown、Click、PreviewKeyDown |

关键表达：

> WPF 的路由事件解决“子控件事件如何被父控件感知”的问题，而我们的 EventMediator 主要解决“业务模块之间如何解耦通信”的问题。电视端页面交互更偏业务状态流转，不一定需要事件沿 UI 树传播，所以扁平事件总线更符合成本收益。

需要主动说明的不足：

- 静态字典不是线程安全的。
- 事件名是字符串，缺少编译期检查。
- 命名空间隔离通过 `StackTrace` 反射获取调用者命名空间，高频事件下有性能成本。
- 订阅者仍然是强引用，需要规范 `Remove`，否则可能有生命周期问题。

## 8. 从 WPF 学到的设计思想

这个项目虽然是裁剪版，但可以借 WPF 的思想来解释它。

### 8.1 属性通知思想

WPF 的依赖属性变化链路大致是：

```text
SetValue
  -> 验证
  -> 强制
  -> 存储有效值
  -> 通知绑定/布局/渲染
```

PortableMVVM 简化成：

```text
SetProperty
  -> 相等性判断
  -> 字段赋值
  -> PropertyChanged
```

两者共同思想是：状态变化不应该散落在 UI 代码中，而应该通过统一入口触发通知。

### 8.2 绑定思想

WPF 的 BindingExpression 很强，能处理：

- OneWay / TwoWay / OneTime / OneWayToSource。
- Converter。
- 多级属性路径。
- 弱事件监听。
- DataContext 继承。
- 跨线程 Dispatcher 调度。

PortableMVVM 只保留：

- ViewModel 属性名映射。
- ViewModel 到 View 的通知。
- 回调式刷新。

这体现的是“按场景裁剪”：

> 框架能力不是越全越好，嵌入式/电视端更看重确定性、低开销、可控生命周期。

### 8.3 事件思想

WPF 路由事件用于 UI 树内传播，EventMediator 用于模块间广播。它们都体现了一个思想：事件源不应该强依赖事件处理者。

区别在于：

- WPF 关心“沿树传播”和 `Handled` 控制。
- EventMediator 关心“命名空间隔离”和“订阅者异常隔离”。

### 8.4 性能思想

WPF 内部有大量性能优化：

- 全局索引代替字符串查找。
- FrugalMap 根据数量选择紧凑存储。
- 弱事件避免泄漏。
- Dispatcher 保证 UI 线程模型。
- BindingExpression 只监听相关属性。

PortableMVVM 的性能思想更朴素：

- 少做事。
- 少引入层级。
- 少维护复杂状态。
- 单向传播减少循环同步。
- 手动绑定减少自动扫描和路径追踪。
- 静默集合操作减少无效刷新。

这是面试里非常重要的点：轻量不是“不懂复杂框架”，而是知道复杂框架解决什么问题，也知道当前场景不需要全部引入。

## 9. 面试叙事模板

可以按这个顺序讲项目：

### 9.1 背景

> 我们的运行环境是 Tizen 电视，资源相对受限，输入主要来自遥控器，和 PC 桌面复杂表单不同。因此我们没有直接照搬 WPF 的完整 MVVM/Binding 体系，而是做了一个轻量裁剪版。

### 9.2 目标

> 目标是让页面状态和业务逻辑解耦，同时控制运行时开销。ViewModel 负责状态，View 订阅状态变化并刷新，模块之间通过事件中介通信，避免互相直接引用。

### 9.3 设计

> 框架分为四块：ModelBase 做属性变更通知，BindData 做 ViewModel 到 View 的手动单向绑定，DataCollectionBase 做列表变更通知，EventMediator 做跨模块发布订阅。

### 9.4 取舍

> 我们放弃自动双向绑定和依赖属性系统，是因为电视端交互以固定按键为主，View 到 ViewModel 可以用显式命令处理；如果引入完整双向绑定，会带来额外监听、生命周期和循环更新问题。对这个场景来说，单向数据流更可控。

### 9.5 结果

> 最终把 UI 更新链路收敛成统一路径：ViewModel 变化触发 PropertyChanged，绑定层或事件总线消费通知，然后驱动 View 或集合刷新。这样模块耦合降低，状态变化更容易追踪，也更适合低性能设备。

## 10. 简历项目描述可直接使用

版本一，偏业务落地：

> 设计并实现面向 Tizen TV 的轻量级 MVVM 框架，基于 `ModelBase.SetProperty` 封装属性变更通知，通过 `BindData` 建立 ViewModel 到 View 的单向绑定映射，并结合 `DataCollectionBase` 实现列表数据变更通知，降低电视端页面状态刷新代码耦合度。

版本二，偏架构能力：

> 设计裁剪版 MVVM + EventMediator 架构，抽象 `PropertyChanged`、手动绑定、集合通知和发布订阅机制，在资源受限设备上替代 WPF 式重型依赖属性与自动双向绑定方案，实现低开销、可追踪、可控生命周期的数据流。

版本三，偏事件框架：

> 实现全局 EventMediator 事件中介框架，支持命名空间隔离、多订阅者分发、事件移除和订阅者异常隔离，用发布订阅模型解耦登录、播放、数据刷新等跨模块通信。

版本四，偏对比学习：

> 对比 WPF 依赖属性、BindingExpression、ObservableCollection 和 RoutedEvent 机制，结合电视端遥控器输入和资源限制，对 MVVM 能力进行场景化裁剪，保留属性通知与模块解耦核心能力，避免完整绑定引擎带来的额外复杂度。

## 11. 面试官可能追问与回答

### Q1：为什么不用 WPF 的双向绑定思想？

可以回答：

> 双向绑定适合桌面表单场景，比如 TextBox 输入后自动回写 ViewModel。但电视端主要是遥控器按键，输入路径是有限且明确的。我们更希望 ViewModel 是唯一状态源，View 只根据状态刷新。View 到 ViewModel 通过按键命令显式处理，这样链路更清楚，也避免双向绑定的循环通知、更新时机和生命周期管理成本。

### Q2：单向绑定会不会不够用？

可以回答：

> 对通用 UI 框架来说不够，但对当前场景够用。电视端复杂输入少，状态变化多来自业务请求、页面切换、焦点变化、遥控器命令。真正需要输入回写的少数场景，比如搜索键盘，可以单独封装组件或显式调用 ViewModel 方法，不需要把整个框架升级成默认双向绑定。

### Q3：EventMediator 和普通事件有什么区别？

可以回答：

> 普通事件通常要求发布者持有订阅者或至少暴露实例引用，模块关系容易变成网状。EventMediator 通过事件名做中介，发布者只负责 Trigger，订阅者只负责 On，双方不直接依赖。它更适合登录状态、数据刷新、播放状态这类跨模块广播。

### Q4：EventMediator 和 WPF 路由事件有什么区别？

可以回答：

> WPF 路由事件是 UI 树事件传播机制，解决组合控件里子元素事件如何冒泡到父元素的问题。EventMediator 是业务模块通信机制，不依赖 UI 树。我们的电视端场景更需要模块间状态通知，不需要复杂的冒泡/隧道和 Handled 机制，所以用扁平发布订阅更轻。

### Q5：这个框架有哪些风险？

可以回答：

> 主要有四类：第一，事件订阅是强引用，忘记解绑可能泄漏；第二，EventMediator 的静态字典不是线程安全的；第三，BindData 用反射取属性，高频场景需要缓存；第四，集合通知语义还不完整，例如 Add 和 Clear 是否通知需要统一规范。这些是后续生产化增强方向。

### Q6：如果让你继续优化，你会怎么做？

建议回答顺序：

1. 先补生命周期安全：规范 `Dispose`，必要时引入弱事件。
2. 再补性能：缓存 `PropertyInfo` 或编译属性访问委托，减少反射。
3. 再补集合语义：泛型化 `DataCollectionBase<T>`，增加 `AddRange`、`Reset`、`Clear` 通知。
4. 再补事件安全：事件名常量化/枚举化，静态字典加锁或使用并发集合。
5. 最后按需补双向绑定、Converter、多级路径，而不是一开始就做完整 WPF。

## 12. 口述版本

### 12.1 一分钟版本

> 这个项目是我们在 Tizen TV 资源受限环境下做的轻量级 MVVM 和事件中介框架。它没有照搬 WPF 的依赖属性、完整双向绑定和路由事件，而是保留最核心的属性通知、单向绑定、集合通知和发布订阅。因为电视端输入主要是遥控器按键，View 到 ViewModel 的变化可以通过显式命令处理，真正高频的是 ViewModel 状态变化后驱动 View 刷新。所以我们设计成 ViewModel 是状态源，属性变化通过 `PropertyChanged` 通知，再由 `BindData` 或 `EventMediator` 分发到 View 和其他模块。这样既降低了模块耦合，也减少了完整绑定引擎在低性能设备上的运行时开销。

### 12.2 三分钟版本

> 这个项目可以分成两部分：一个轻量 MVVM 框架和一个 EventMediator 事件中介框架。背景是我们的运行平台是 Tizen TV，设备资源有限，输入模型也和 PC 不一样，主要是遥控器上下左右、确认、返回这些固定按键。所以我们没有直接使用 WPF 那种完整的依赖属性和双向绑定思想，而是做了场景化裁剪。
>
> MVVM 这部分里，`ModelBase` 负责属性变更通知，ViewModel 属性通过 `SetProperty` 统一赋值和触发 `PropertyChanged`；`BindData` 维护 View 侧属性类型和 ViewModel 属性名之间的映射，收到属性变化后回调 View 更新；`DataCollectionBase` 提供轻量集合变更通知，适合电视端列表刷新、焦点移动和批量静默更新。
>
> EventMediator 则解决跨模块通信问题。比如登录状态、播放状态、数据刷新这类事件，不希望模块之间互相持有引用，就通过 `On`、`Trigger`、`Remove` 做发布订阅。它还支持命名空间隔离，避免同名事件冲突；触发时对每个订阅者单独捕获异常，避免一个模块失败影响其他模块。
>
> 如果和 WPF 比较，WPF 的依赖属性、BindingExpression、WeakEventManager、路由事件是为了复杂桌面 UI 服务的，能力很强，但成本也高。我们的框架更强调低开销和确定性：单向数据流、显式事件、少量运行时状态。最终解决的是电视端页面状态同步和模块解耦问题，让 UI 刷新路径从散落的直接调用变成统一的“ViewModel 变化 -> 通知 -> 绑定/事件分发 -> View 更新”。

## 13. 项目的精华总结

这个项目最值得写进简历的不是“实现了一个迷你 WPF”，而是：

- 你理解 MVVM 的本质是状态、通知和解耦。
- 你知道 WPF 的完整能力解决什么复杂问题。
- 你能根据 Tizen TV 的平台约束做合理裁剪。
- 你能用单向数据流降低复杂度。
- 你能用事件中介减少模块耦合。
- 你能识别轻量实现的边界，并提出工程化演进路线。

一句话收束：

> PortableMVVM 的设计思想是：在资源受限、输入模型固定的电视端，不追求通用 UI 框架的完整能力，而是保留 MVVM 中最有价值的属性通知、单向绑定和事件解耦，用更短、更确定的数据流解决页面状态同步和跨模块通信问题。
