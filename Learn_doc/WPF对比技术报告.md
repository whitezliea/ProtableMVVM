# PortableMVVM 与 WPF 依赖属性系统 — 技术对比报告

> 基于 WPF 6.0.33 源码与 PortableMVVM 框架的深度对比分析

---

## 目录

1. [对比总览](#1-对比总览)
2. [属性值系统](#2-属性值系统)
3. [数据绑定系统](#3-数据绑定系统)
4. [属性变更通知与回调](#4-属性变更通知与回调)
5. [集合变更通知](#5-集合变更通知)
6. [事件系统](#6-事件系统)
7. [元数据系统](#7-元数据系统)
8. [样式与触发器](#8-样式与触发器)
9. [线程模型与性能优化](#9-线程模型与性能优化)
10. [功能缺失清单与补充思路](#10-功能缺失清单与补充思路)

---

## 1. 对比总览

### 1.1 设计定位差异

| 维度 | PortableMVVM | WPF 依赖属性系统 |
|------|-------------|----------------|
| **定位** | 轻量级 MVVM 属性通知框架 | UI 属性值引擎（Property Engine） |
| **核心模型** | CLR 属性 + 事件回调 | 依赖属性（全局注册 + 多层值解析） |
| **值存储** | 对象字段直接存储 | 排序数组 `EffectiveValueEntry[]` + 二分搜索 |
| **绑定能力** | 手动单向绑定（int 映射 + 回调） | 声明式双向绑定（BindingExpression + PropertyPath） |
| **事件模型** | 静态事件总线（命名空间隔离） | 路由事件（冒泡/隧道/直接） |
| **值优先级** | 无（单一来源） | 13 层优先级 + 3 层修饰符 |
| **继承传播** | 无 | 属性值沿视觉树/逻辑树继承 |
| **运行平台** | 跨平台（.NET 10.0 控制台） | Windows 专用（WPF UI 框架） |

### 1.2 功能覆盖度一览

| 功能域 | PortableMVVM 现状 | WPF 对应能力 | 差距等级 |
|--------|-------------------|-------------|---------|
| 属性变更通知 | ✅ SetProperty + RaisePropertyChanged | ✅ PropertyChangedCallback | 低 |
| 值验证 | ❌ 无 | ✅ ValidateValueCallback | 高 |
| 值强制 | ❌ 无 | ✅ CoerceValueCallback | 高 |
| 值优先级 | ❌ 无 | ✅ 13层基础值源 + 3层修饰符 | 高 |
| 单向绑定 | ✅ BindData（ViewModel→View） | ✅ OneWay / OneTime | 中 |
| 双向绑定 | ❌ 无 | ✅ TwoWay / OneWayToSource | 高 |
| 绑定模式选择 | ❌ 固定单向 | ✅ 5种模式可选 | 高 |
| 属性路径 | ❌ 仅单层属性名 | ✅ PropertyPath（多级嵌套+索引器） | 高 |
| 值转换 | ❌ 无 | ✅ IValueConverter | 中 |
| 弱引用/弱事件 | ❌ 强引用委托 | ✅ PropertyChangedEventManager | 高 |
| DataContext 继承 | ❌ 无 | ✅ 沿逻辑树自动传播 | 中 |
| 属性值继承 | ❌ 无 | ✅ Inherits 元数据标志 | 高 |
| 附加属性 | ❌ 无 | ✅ RegisterAttached | 中 |
| 元数据系统 | ❌ 无 | ✅ 三层元数据继承链 | 高 |
| 只读属性 | ❌ 无 | ✅ RegisterReadOnly + DependencyPropertyKey | 低 |
| 集合变更通知 | ✅ DataCollectionBase | ✅ ObservableCollection + CollectionView | 中 |
| 多绑定聚合 | ❌ 无 | ✅ MultiBinding + IMultiValueConverter | 中 |
| 优先绑定 | ❌ 无 | ✅ PriorityBinding | 低 |
| 样式系统 | ❌ 无 | ✅ Style + Setter + BasedOn | 高 |
| 触发器 | ❌ 无 | ✅ 4种Trigger | 高 |
| 路由事件 | ❌ 静态总线 | ✅ Bubble/Tunnel/Direct | 高 |
| 值来源追踪 | ❌ 无 | ✅ SetValue / SetCurrentValue 区分 | 中 |
| 线程安全 | ❌ 无保护 | ✅ Dispatcher 线程亲和性 | 中 |

---

## 2. 属性值系统

### 2.1 PortableMVVM 现状

PortableMVVM 的属性值系统极为简洁——本质上就是 CLR 属性 + `SetProperty` 方法：

```
用户设置属性值
    │
    ▼
SetProperty<T>(ref field, value)
    │
    ├→ null 值特殊比较
    ├→ 原始类型使用 object.Equals 比较
    ├→ 引用类型直接赋值（不做相等检查）
    │
    ▼
RaiseProperyChanged(propertyName)
    │
    ▼
PropertyChanged 事件触发
```

**核心特征：**
- 属性值只有一个来源——本地赋值
- 没有默认值概念（依赖字段初始值）
- 没有值继承、样式覆盖、动画覆盖等机制
- 引用类型不做相等检查，每次赋值都触发通知

### 2.2 WPF 对应能力

WPF 的属性值是一个**多层解析引擎**：

```
GetValue(DependencyProperty)
    │
    ├→ 1. 检查 Coerced 修饰符
    ├→ 2. 检查 Animated 修饰符
    ├→ 3. 检查 Expression 修饰符（数据绑定值）
    │
    ▼ 基础值源按优先级从高到低：
    ├→ Local (SetValue 设置)
    ├→ ParentTemplateTrigger
    ├→ ParentTemplate
    ├→ ImplicitReference
    ├→ StyleTrigger
    ├→ TemplateTrigger
    ├→ Style Setter
    ├→ ThemeStyleTrigger
    ├→ ThemeStyle Setter
    ├→ Inherited (从父元素继承)
    └→ Default (元数据默认值)
```

### 2.3 核心差距

| 缺失功能 | 说明 |
|---------|------|
| **值优先级系统** | PortableMVVM 属性值只有单一来源，无法表达"默认值 → 样式覆盖 → 本地值覆盖 → 动画覆盖"的级联语义 |
| **值继承** | 没有"属性值沿对象树自动传播"的机制，父对象设置 DataContext 不会自动影响子对象 |
| **EffectiveValueEntry** | 没有独立于对象的值存储结构，无法为一个属性同时保存多个层次的值 |
| **ModifiedValue 修饰符栈** | 没有"基础值 + 表达式值 + 动画值 + 强制值"的分层存储 |
| **SetCurrentValue vs SetValue** | 没有区分"改变值但保留值来源"的能力 |

### 2.4 官方功能的作用与场景

**值优先级系统：** 为什么需要？

WPF 是一个声明式 UI 框架。同一个按钮的 `Background` 可能同时受到以下影响：
- 元数据默认值（`Brushes.Transparent`）
- 主题样式（操作系统主题定义的按钮颜色）
- 显式样式（开发者写的 `<Style>`）
- 样式触发器（鼠标悬停变蓝）
- 代码设置（`btn.Background = Green`）
- 动画（按钮闪烁）

如果没有优先级系统，这些值会互相冲突，无法确定最终应该显示什么颜色。优先级系统让每一种值来源都有明确的"权重"，系统自动按权重解析出最终值。

**值继承：** 为什么需要？

WPF 的 `DataContext` 是最常用的绑定源。如果每个子控件都要手动设置 `DataContext`，XAML 会极其冗余。值继承让开发者在 Window 级别设置一次 `DataContext`，所有子控件自动继承，大幅减少样板代码。

---

## 3. 数据绑定系统

### 3.1 PortableMVVM 现状——BindData

```
BindData 的工作流程：
    │
    ├→ AddBindData(propertyType, vm, "PropertyName")
    │   注册：int 类型的 propertyType → ViewModel 属性名 的映射
    │
    ├→ 订阅 viewModel.PropertyChanged 事件
    │
    ├→ 属性变更时 → onVMPropertyChanged
    │   ├→ 通过属性名查找 propertyType
    │   ├→ 通过反射获取 PropertyInfo
    │   └→ 调用回调 onPropertyChangeCB(propertyType, propertyInfo, vm)
    │
    └→ Dispose() 取消订阅
```

**核心特征：**
- 仅支持 **ViewModel → View** 方向（单向）
- 用 `int propertyType` 代替属性标识（类似 WPF 的 DependencyProperty 全局索引，但仅用于映射）
- 回调中需要手动通过反射读取属性值
- 一个 BindData 实例只能绑定一个 ViewModel
- 没有值转换、路径解析、更新触发控制

### 3.2 WPF 对应能力——BindingExpression

```
WPF 数据绑定架构：
    │
    Binding（配置对象）
    │  Path / Mode / Converter / UpdateSourceTrigger / ...
    │
    └→ 创建 BindingExpression（运行时实例）
        │
        ├→ PropertyPath 解析
        │   支持：A.B.C、Items[0]、(DockPanel.Dock)
        │
        ├→ ClrBindingWorker 监听源属性
        │   使用 PropertyChangedEventManager（弱事件）
        │
        ├→ 值传输
        │   Source→Target: TransferValue()（含类型转换）
        │   Target→Source: UpdateSource()（TwoWay 模式）
        │
        └→ 生命周期管理
            Attach → Activate → Transfer → Detach
```

**5 种绑定模式：**

| 模式 | 方向 | 使用场景 |
|------|------|---------|
| `OneWay` | Source→Target | 显示数据（如 TextBlock 显示 ViewModel.Name） |
| `TwoWay` | Source↔Target | 表单输入（如 TextBox 绑定 ViewModel.Name，输入自动回写） |
| `OneWayToSource` | Target→Source | 仅上传（如密码框，仅将用户输入传给 ViewModel） |
| `OneTime` | Source→Target（仅一次） | 性能优化，不需要跟踪变化的场景 |
| `Default` | 取决于属性元数据 | FrameworkPropertyMetadata.BindsTwoWayByDefault 控制 |

### 3.3 核心差距

| 缺失功能 | 说明 |
|---------|------|
| **双向绑定** | BindData 只能从 ViewModel 到 View，无法将 View 的变更自动回写到 ViewModel |
| **绑定模式选择** | 没有模式概念，固定为"单向监听+回调" |
| **PropertyPath 多级路径** | 只能绑定直接属性名，不支持 `Customer.Address.Street` 这种链式路径 |
| **IValueConverter 值转换** | 没有在绑定过程中转换值类型/格式的机制（如 bool→Visibility） |
| **UpdateSourceTrigger** | 没有控制"何时将 View 值回写 ViewModel"的能力（每次按键 vs 失焦 vs 手动） |
| **弱事件模式** | BindData 持有 ViewModel 的强引用委托，如果忘记 Dispose 会导致内存泄漏 |
| **DataContext 自动解析** | 没有自动查找绑定源的机制，必须手动传入 ViewModel |
| **MultiBinding / PriorityBinding** | 没有多源聚合绑定和优先级绑定 |
| **绑定生命周期** | 没有 Attach/Activate/Detach 状态管理，绑定始终处于"活跃"状态 |

### 3.4 官方功能的作用与场景

**双向绑定（TwoWay）：** 为什么需要？

这是 MVVM 模式的核心需求。用户在 UI 输入数据（如 TextBox 输入姓名），这个值需要自动同步回 ViewModel 的属性。如果没有双向绑定，开发者必须在 View 的代码隐藏（code-behind）中手动写 `TextChanged` 事件处理器来更新 ViewModel，这就破坏了 MVVM 的关注点分离。

**IValueConverter：** 为什么需要？

ViewModel 的属性类型和 View 需要的类型经常不一致。例如：
- ViewModel 有 `bool IsEnabled`，View 需要 `Visibility.Visible / Collapsed`
- ViewModel 有 `DateTime Birthday`，View 需要显示 `"1990-01-15"`
- ViewModel 有 `decimal Price`，View 需要显示 `"¥99.00"`

IValueConverter 让这些转换逻辑可复用、可测试、可声明，而不是散落在各处代码中。

**弱事件模式：** 为什么需要？

WPF 中一个 Window 可能有上百个绑定，每个绑定都监听源对象的 PropertyChanged。如果使用普通事件订阅（C# 委托），源对象会持有目标对象的强引用，即使目标对象已从视觉树移除也无法被 GC 回收，造成内存泄漏。弱事件模式通过 `WeakReference` 打破这个引用链。

**UpdateSourceTrigger：** 为什么需要？

TwoWay 绑定中，View 值何时回写 ViewModel 是有讲究的：
- `PropertyChanged`：每次按键立即回写（适合搜索框实时筛选）
- `LostFocus`：失焦时回写（适合表单字段，避免频繁触发验证）
- `Explicit`：代码显式调用时回写（适合"提交"按钮触发的场景）

没有这个控制，要么性能浪费（频繁回写），要么行为不符合用户预期。

---

## 4. 属性变更通知与回调

### 4.1 PortableMVVM 现状

```
SetProperty<T>(ref field, value, propertyName)
    │
    ├→ 值比较（仅原始类型 + null）
    │   相同 → return false（不通知）
    │   不同 → 赋值
    │
    └→ RaiseProperyChanged(propertyName)
        │
        └→ PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName, parameter))
```

PortableMVVM 只有一层回调——`PropertyChanged` 事件。

### 4.2 WPF 对应能力——三层回调

```
SetValueCommon()
    │
    ├→ 1. ValidateValueCallback（值设置前）
    │   输入：即将设置的值
    │   输出：bool（true=通过，false=拒绝并抛异常）
    │   作用：全局值验证，拒绝不合法的值
    │
    ├→ 2. CoerceValueCallback（值设置中，可替换值）
    │   输入：当前对象 + 即将设置的值
    │   输出：替换后的值
    │   作用：值约束/范围限制
    │
    └→ 3. PropertyChangedCallback（值已生效后）
        输入：当前对象 + 旧值 + 新值
        输出：无（副作用回调）
        作用：触发布局/渲染/通知/级联更新
```

### 4.3 核心差距

| 缺失功能 | 说明 |
|---------|------|
| **ValidateValueCallback** | 没有在值设置前进行全局验证的机制，无法阻止不合法的值被设置 |
| **CoerceValueCallback** | 没有在值生效前"修正"值的能力，如确保 Value 在 Minimum 和 Maximum 之间 |
| **回调分层** | 所有逻辑混在 SetProperty 中，无法区分"验证→修正→响应"三个阶段 |
| **旧值传递** | PropertyChangedEventArgs 只传递属性名和附加参数，不传递旧值，回调方无法知道"从什么变到什么" |
| **回调元数据关联** | 回调是运行时事件订阅，不是注册时元数据定义，无法做到"同一属性在不同派生类有不同回调行为" |
| **依赖属性重新强制** | 没有 `CoerceValue()` 公开 API，无法在其他属性变化时触发关联属性的重新约束 |

### 4.4 官方功能的作用与场景

**ValidateValueCallback：** 为什么需要？

它是属性的"守门员"。例如 `Width` 属性必须 ≥ 0，`FontSize` 必须 > 0。如果允许任意值通过，后续的布局和渲染逻辑可能崩溃。这个回调在 `Register()` 时指定，对所有实例全局生效，且不能被 `OverrideMetadata` 覆盖，确保了"基本不变量"不被派生类破坏。

**CoerceValueCallback：** 为什么需要？

经典场景是 `ProgressBar`：`Value` 必须在 `Minimum` 和 `Maximum` 之间。当用户设置 `Maximum = 50`，但当前 `Value = 80`，CoerceValueCallback 会自动将 Value 修正为 50。更重要的是，当 `Maximum` 属性变化时，可以调用 `CoerceValue(ValueProperty)` 触发 Value 的重新约束，形成属性间的联动。

这与 ValidateValueCallback 的区别是：Validate 是"通过/拒绝"的二选一，Coerce 是"接受但修正"，更温和且不抛异常。

---

## 5. 集合变更通知

### 5.1 PortableMVVM 现状——DataCollectionBase

```
DataCollectionBase
    ├→ 继承 ModelBase（同时拥有 PropertyChanged + CollectionChanged）
    ├→ 内部存储：List<object>
    ├→ 操作方法：
    │   AddModel(item)         → 不触发事件 ⚠️
    │   InsertModel(index, item, sendEvent) → 触发 Add 事件
    │   RemoveModel(index, sendEvent)       → 触发 Remove 事件
    │   MoveModel(oldIndex, newIndex)       → 触发 Move 事件
    │   ClearAll()             → 不触发事件 ⚠️
    │
    └→ 异常保护：RaiseCollectionChanged 包含 try-catch
```

**关键问题：**
- `AddModel` 不触发事件，与 `InsertModel` 行为不一致
- `ClearAll` 不触发事件
- 集合使用 `List<object>` 而非泛型，缺乏类型安全
- 没有批量操作通知（AddRange 等）
- 没有集合视图（过滤、排序、分组）

### 5.2 WPF 对应能力

WPF 提供了更完整的集合可观察体系：

| 组件 | 功能 |
|------|------|
| `ObservableCollection<T>` | 泛型可观察集合，所有操作都触发 CollectionChanged |
| `ICollectionView` | 集合视图——过滤、排序、分组、当前项跟踪 |
| `BindingList<T>` | 支持可编辑列表（IBindingList），WinForms 兼容 |
| `CollectionViewSource` | XAML 中声明式定义集合视图 |
| `ReadOnlyObservableCollection<T>` | 只读包装，仍可监听内部集合变更 |

### 5.3 核心差距

| 缺失功能 | 说明 |
|---------|------|
| **一致的变更通知** | AddModel 不触发事件是设计缺陷，WPF 的 ObservableCollection.Add 始终触发 |
| **Clear/Reset 通知** | ClearAll 不触发事件，WPF 的 Clear 触发 Reset 操作通知 |
| **泛型类型安全** | `List<object>` 无类型约束，WPF 使用 `ObservableCollection<T>` |
| **集合视图（ICollectionView）** | 没有过滤、排序、分组能力 |
| **当前项跟踪** | 没有跟踪"集合中当前选中项"的机制 |
| **批量操作通知** | 没有 AddRange / Reset 等高效批量通知 |
| **项级属性监听** | 集合中项的属性变化不会向上传播（WPF 通过监听每个项的 PropertyChanged 实现） |

---

## 6. 事件系统

### 6.1 PortableMVVM 现状——EventMediator

```
EventMediator（静态事件总线）
    │
    ├→ On(eventName, handler)     → 订阅事件
    ├→ Trigger(eventName, para)   → 触发事件
    ├→ Remove(eventName, handler) → 取消订阅
    │
    ├→ 命名空间隔离：
    │   通过 StackTrace 反射获取调用者命名空间
    │   事件键 = "{命名空间}-{事件名}"
    │
    └→ 异常隔离：
        单个订阅者异常不影响其他订阅者
```

**核心特征：**
- 全局静态，无实例概念
- 事件名通过反射自动添加命名空间前缀
- 委托强引用（可能导致内存泄漏）
- 没有事件传播方向概念
- 没有路由策略

### 6.2 WPF 对应能力——路由事件

```
RoutedEvent（路由事件系统）
    │
    ├→ 注册：EventManager.RegisterRoutedEvent()
    │   全局唯一索引，类似 DependencyProperty
    │
    ├→ 三种路由策略：
    │   Bubble  → 子→父（最常用，如 Button.Click 冒泡到 Window）
    │   Tunnel  → 父→子（预览事件，如 PreviewKeyDown 先于 KeyDown）
    │   Direct  → 仅源（类似 CLR 事件）
    │
    ├→ 事件路由构建：
    │   EventRoute 类按视觉树构建传播路径
    │   事件沿路径依次调用每个节点的处理器
    │
    └→ 与属性系统交互：
        属性变更可触发路由事件
        路由事件可修改依赖属性
```

### 6.3 核心差距

| 缺失功能 | 说明 |
|---------|------|
| **路由策略** | EventMediator 是扁平的"发布-订阅"模型，没有沿对象树传播的能力 |
| **冒泡事件** | 无法实现"子控件事件被父控件捕获"的模式（如 Button 内部 Image 的点击冒泡到 Button） |
| **隧道事件（预览）** | 无法实现"父控件先于子控件处理事件"的预览模式 |
| **事件路由构建** | 没有对象树，也无法沿树构建事件传播路径 |
| **弱引用事件** | 委托是强引用，容易导致内存泄漏 |
| **事件与属性的联动** | 路由事件可以触发属性变更（如 IsMouseOver），属性变更也可以触发路由事件，EventMediator 没有这种联动 |
| **全局注册表** | EventMediator 用 Dictionary<string, Delegate> 而非全局索引，性能和唯一性保证较弱 |
| **StackTrace 反射的性能开销** | 每次订阅/触发都要获取调用栈，在高频场景下是性能瓶颈 |

### 6.4 官方功能的作用与场景

**冒泡路由事件：** 为什么需要？

WPF 的控件是组合式的——一个 Button 内部可能包含 Border、ContentPresenter、TextBlock 等多层元素。用户点击 TextBlock 时，事件需要冒泡到 Button 才能触发 Click。如果没有冒泡，Button 需要为每个内部子元素单独注册事件处理器，这极其冗余。

**隧道事件（Preview）：** 为什么需要？

隧道事件让父控件有机会在子控件之前"拦截"事件。例如：
- `PreviewKeyDown`：Window 可以拦截按键，实现全局快捷键
- `PreviewMouseDown`：父容器可以在子控件响应前取消点击（如权限控制）

这种"先预览后处理"的双通道设计是 WPF 事件系统的核心优势。

---

## 7. 元数据系统

### 7.1 PortableMVVM 现状

PortableMVVM **没有元数据系统**。属性的行为（是否通知、如何比较、是否可继承等）全部硬编码在 `ModelBase.SetProperty` 方法中。

### 7.2 WPF 对应能力——三层元数据继承链

```
PropertyMetadata（WindowsBase）
    ├→ DefaultValue              默认值
    ├→ PropertyChangedCallback   变更回调
    ├→ CoerceValueCallback       强制回调
    ├→ IsInherited               是否可继承
    └→ DefaultValueFactory       默认值工厂
        │
        └→ UIPropertyMetadata（PresentationCore）
            └→ IsAnimationProhibited  是否禁止动画
                │
                └→ FrameworkPropertyMetadata（PresentationFramework）
                    ├→ AffectsMeasure     影响测量
                    ├→ AffectsArrange     影响排列
                    ├→ AffectsRender      影响渲染
                    ├→ BindsTwoWayByDefault 默认双向绑定
                    ├→ NotDataBindable    禁止绑定
                    └→ DefaultUpdateSourceTrigger 默认更新触发
```

**OverrideMetadata 机制：** 派生类可以覆盖基类属性的元数据，实现"同一属性，不同类中行为不同"。

### 7.3 核心差距

| 缺失功能 | 说明 |
|---------|------|
| **默认值定义** | 没有在属性级别声明默认值的机制，依赖字段初始化 |
| **元数据覆盖** | 派生类无法改变属性的行为（如变更比较逻辑、添加回调） |
| **AffectsMeasure/Arrange/Render** | 没有声明"属性变更影响何种 UI 行为"的能力 |
| **BindsTwoWayByDefault** | 没有声明"此属性默认使用双向绑定"的元数据 |
| **元数据合并** | 没有"基类元数据 + 派生类覆盖 = 最终元数据"的合并机制 |
| **元数据密封** | 没有 Seal() 机制防止运行时修改元数据 |

---

## 8. 样式与触发器

### 8.1 PortableMVVM 现状

PortableMVVM **没有样式和触发器系统**。属性值只能通过代码直接赋值。

### 8.2 WPF 对应能力

| 组件 | 功能 | 使用场景 |
|------|------|---------|
| `Style` | 属性值的批量设置 + 继承（BasedOn） | 统一控件外观 |
| `Setter` | 静态属性值设置 | `<Setter Property="Background" Value="Red"/>` |
| `Trigger` | 条件性属性值覆盖 | 鼠标悬停变色 `IsMouseOver=true → Background=Blue` |
| `MultiTrigger` | 多条件同时满足 | 同时满足多个状态才改变外观 |
| `DataTrigger` | CLR 属性绑定值条件 | ViewModel 属性变化改变 UI |
| `ControlTemplate` | 控件可视化结构替换 | 完全自定义控件外观 |
| `DataTemplate` | 数据对象可视化表示 | 定义列表项的渲染方式 |

**关键点：** 样式和触发器是属性值优先级系统的重要值来源（`Style=5`, `StyleTrigger=7`, `TemplateTrigger=6`），正是有了多层优先级，Style 的值可以被 Trigger 临时覆盖，Trigger 条件消失后值自动恢复。

---

## 9. 线程模型与性能优化

### 9.1 PortableMVVM 现状

- **线程安全：** 无任何保护机制，所有操作都不是线程安全的
- **存储效率：** 使用普通对象字段存储属性值
- **比较效率：** 原始类型用 `object.Equals`（有装箱开销）
- **反射开销：** BindData 每次属性变更都通过反射获取 PropertyInfo
- **事件存储：** EventMediator 使用 `Dictionary<string, Delegate>`

### 9.2 WPF 对应能力

| 优化技术 | 效果 |
|---------|------|
| 排序数组 + 二分搜索 | 稀疏属性场景下比哈希表内存更优 |
| 位打包 `_packedData` | 多个布尔标志+索引打包到一个 int 中 |
| 布尔装箱缓存 `BooleanBoxes` | 避免重复 `bool` 装箱分配 |
| 延迟引用 `DeferredReference` | 昂贵默认值延迟到首次访问时创建 |
| Freezable 冻结 | 不可变对象可安全共享和跨线程 |
| Dispatcher 线程亲和性 | `VerifyAccess()` 确保正确线程访问 |
| 弱事件模式 | 防止事件订阅导致的内存泄漏 |
| 全局索引 `GlobalIndex` | 属性查找 O(1)（数组直接索引） |

---

## 10. 功能缺失清单与补充思路

### 10.1 优先级 P0——核心缺失（MVVM 基本能力）

#### 10.1.1 双向绑定

**现状：** BindData 只支持 ViewModel → View 单向。

**补充思路：**
1. 在 `BindData` 中增加绑定模式枚举（`OneWay` / `TwoWay` / `OneWayToSource` / `OneTime`）
2. 双向绑定需要在回调机制之外，增加"View → ViewModel"的回写通道。可以定义一个 `IBindingTarget` 接口，让 View 端组件实现该接口，在目标值变化时通知 BindData
3. 增加 `UpdateSourceTrigger` 概念，控制回写时机
4. `OneTime` 模式：绑定初始化时读取一次值后自动解绑，适合不需要跟踪变化的场景

**关键设计：** 双向绑定的核心难点在于"View 端变更如何通知 BindData"。WPF 通过依赖属性的 `SetValue` 拦截实现；PortableMVVM 可以要求 View 端组件实现一个接口（如 `INotifyValueChanged`），或者提供 `SetBindingValue(propertyType, newValue)` 方法供 View 调用。

---

#### 10.1.2 值验证与强制回调

**现状：** SetProperty 中只有简单的相等比较，没有验证和约束。

**补充思路：**
1. 在 `ModelBase` 中增加虚方法 `OnPropertyValidating<T>(string propertyName, T value)` 返回 `bool`，`SetProperty` 在赋值前调用
2. 增加 `OnPropertyCoercing<T>(string propertyName, T value)` 返回修正后的值，`SetProperty` 在赋值时使用修正值
3. 修改 `SetProperty` 的调用链为：验证 → 强制 → 赋值 → 通知
4. 增加 `CoerceValue(string propertyName)` 公开方法，允许其他属性变化时触发关联属性的重新约束

**关键设计：** WPF 中 ValidateValueCallback 是静态的（注册时定义，对所有实例生效），CoerceValueCallback 是实例级的（可以通过 OverrideMetadata 覆盖）。PortableMVVM 可以用虚方法实现实例级行为，静态行为用注册机制实现。

---

#### 10.1.3 PropertyChangedEventArgs 缺少旧值

**现状：** 自定义 PropertyChangedEventArgs 只有 `PropertyName` 和 `Parameter`，没有 `OldValue` / `NewValue`。

**补充思路：**
1. 在 `PropertyChangedEventArgs` 中增加 `OldValue` 和 `NewValue` 属性
2. 修改 `SetProperty` 方法，在触发事件时传入旧值和新值
3. 修改 `RaiseProperyChanged` 签名，支持旧值/新值参数

---

### 10.2 优先级 P1——重要增强（生产环境必需）

#### 10.2.1 弱事件模式

**现状：** 事件订阅使用强引用委托，可能导致内存泄漏。

**补充思路：**
1. 实现 `WeakEventManager` 基类，使用 `WeakReference` 持有事件处理器
2. 在 `ModelBase.PropertyChanged` 的事件触发逻辑中，使用弱事件管理器替代直接委托调用
3. `BindData` 订阅 ViewModel 时使用弱引用，即使忘记 Dispose 也不会阻止 ViewModel 被 GC
4. 定期清理已失效的弱引用（可在下次触发时惰性清理）

**关键设计：** WPF 的 `PropertyChangedEventManager` 是一个全局管理器，用 `WeakReference` 持有 listener。PortableMVVM 可以实现一个简化版：在 `ModelBase` 内部维护一个 `List<WeakReference>` 替代 `event PropertyChangedEventHandler`。

---

#### 10.2.2 IValueConverter 值转换

**现状：** 绑定过程中没有值转换机制。

**补充思路：**
1. 定义 `IValueConverter` 接口：`object Convert(object value, Type targetType)` 和 `object ConvertBack(object value, Type sourceType)`
2. 在 `BindData.AddBindData` 中增加可选的 `IValueConverter` 参数
3. 在属性变更回调中，先经过 Converter 转换再传递给 View
4. 双向绑定回写时，经过 `ConvertBack` 反向转换

---

#### 10.2.3 PropertyPath 多级路径

**现状：** 只能绑定直接属性名。

**补充思路：**
1. 定义 `PropertyPath` 类，将 `"Customer.Address.Street"` 解析为路径段数组
2. 在路径的每个级别建立 PropertyChanged 监听
3. 中间级别对象变化时，重新监听下一级别
4. 最终级别值变化时，触发绑定回调

**关键设计：** 这是最复杂的增强之一。中间对象被替换时（如 `Customer` 属性本身变了），需要取消对旧 `Customer.Address` 的监听，重新订阅新 `Customer.Address`。WPF 的 `PropertyPathWorker` 就是在做这件事。

---

#### 10.2.4 属性值继承

**现状：** 没有属性值沿对象树传播的机制。

**补充思路：**
1. 在 `ModelBase` 中增加 `Parent` 属性，构建对象树
2. 在属性元数据中增加 `IsInherited` 标志
3. `GetValue` 逻辑：如果本地未设置且属性标记为可继承 → 沿 Parent 链向上查找
4. 父对象属性变化时，遍历子对象树，更新所有继承该属性的子对象
5. 也可以简化实现：不用对象树，而是用 `EventMediator` 广播"继承属性变更"事件，子对象自行响应

---

#### 10.2.5 集合通知一致性修复

**现状：** `AddModel` 和 `ClearAll` 不触发事件。

**补充思路：**
1. `AddModel` 应触发 `NotifyCollectionChangedAction.Add` 事件
2. `ClearAll` 应触发 `NotifyCollectionChangedAction.Reset` 事件
3. 考虑将 `DataCollectionBase` 改为泛型 `DataCollectionBase<T>`
4. 增加 `AddRange` 方法，触发单次 Reset 通知（比逐个 Add 更高效）
5. 考虑监听集合项的 PropertyChanged 事件，向上传播

---

### 10.3 优先级 P2——进阶增强（框架完整性）

#### 10.3.1 值优先级系统

**补充思路：**
1. 定义 `ValueSource` 枚举：`Default / Inherited / Style / Local`
2. 每个 `ModelBase` 实例维护一个 `Dictionary<string, ValueEntry>`，ValueEntry 存储 `(ValueSource, Value)`
3. `GetValue` 按优先级解析：`Local > Style > Inherited > Default`
4. 提供 `SetValue(source)` 和 `SetCurrentValue()` 两个方法，前者标记为 Local，后者不改变来源
5. 不需要实现 WPF 的全部 13 层优先级，根据 PortableMVVM 的场景选择 3-5 层即可

---

#### 10.3.2 元数据系统

**补充思路：**
1. 定义 `PropertyMetadata` 类，包含：`DefaultValue`、`PropertyChangedCallback`、`CoerceValueCallback`、`IsInherited`、`BindsTwoWayByDefault`
2. 在 `ModelBase` 中增加属性注册机制：`RegisterProperty(name, type, metadata)`
3. 注册的元数据存储在静态字典中，按 `Type + PropertyName` 索引
4. 支持派生类通过 `OverrideMetadata` 覆盖基类属性的元数据
5. 元数据一旦使用（Seal）不可修改

---

#### 10.3.3 只读属性

**补充思路：**
1. 定义 `PropertyKey` 类（类似 WPF 的 `DependencyPropertyKey`），作为只读属性的"写钥匙"
2. `PropertyKey` 只在注册类型内部可见（internal / private），外部只能读不能写
3. `SetProperty` 检查属性是否为只读，如果是且调用者没有 Key 则拒绝赋值

---

#### 10.3.4 附加属性

**补充思路：**
1. 定义 `RegisterAttached(name, propertyType, ownerType, metadata)` 方法
2. 附加属性的值存储在"被附加"的对象上（而非"声明"属性的类型上）
3. 使用 `ModelBase` 实例的独立字典存储附加属性值：`Dictionary<(ownerType, propertyName), object>`
4. 提供 `SetValue(ownerType, propertyName, value)` 和 `GetValue(ownerType, propertyName)` 方法

---

#### 10.3.5 MultiBinding 聚合绑定

**补充思路：**
1. 定义 `IMultiValueConverter` 接口：`object Convert(object[] values, Type targetType)`
2. 在 `BindData` 中支持绑定多个 ViewModel 属性到同一个目标
3. 任一源属性变化时，收集所有源属性的当前值，调用 Converter 聚合后传递给目标

---

### 10.4 优先级 P3——高级特性（WPF 级完整性）

#### 10.4.1 路由事件

**补充思路：**
1. 如果 PortableMVVM 的使用场景包含 UI 树（如游戏 UI 框架、跨平台 UI 框架），则需要实现路由事件
2. 构建"可视树"或"逻辑树"，每个节点知道自己的 Parent 和 Children
3. 定义 `RoutingStrategy` 枚举：`Bubble / Tunnel / Direct`
4. 事件触发时，按策略构建传播路径，沿路径依次调用处理器
5. 如果没有 UI 树，EventMediator 的发布-订阅模式已经足够，不需要路由事件

---

#### 10.4.2 样式与触发器

**补充思路：**
1. 定义 `Style` 类：包含 `Setters` 和 `Triggers` 列表
2. `Setter` 定义 `PropertyName + Value`，应用时将属性值设为 Style 来源
3. `Trigger` 定义 `Condition + Setter`，条件满足时覆盖 Style 值
4. 这依赖值优先级系统——`StyleTrigger` 优先级高于 `Style`
5. 触发器条件本质上是属性绑定 + 值比较，可复用已有的绑定系统

---

#### 10.4.3 线程安全

**补充思路：**
1. 决定线程模型：线程亲和性（WPF 方式）还是线程安全（并发访问）
2. 如果选择线程亲和性：增加 `VerifyAccess()` 检查，所有公共 API 确保在正确线程调用
3. 如果选择线程安全：使用锁或 `ConcurrentDictionary` 保护共享状态
4. `EventMediator` 的静态字典需要线程安全保护（目前完全没有）
5. `ModelBase.PropertyChanged` 事件的触发需要考虑多线程订阅/取消订阅的竞态条件

---

## 附录：架构演进路线图

```
Phase 1 — 核心补全 (P0)
─────────────────────
  ├→ 双向绑定支持
  ├→ 值验证 + 强制回调
  └→ PropertyChangedEventArgs 增加旧值/新值

Phase 2 — 生产增强 (P1)
─────────────────────
  ├→ 弱事件模式
  ├→ IValueConverter
  ├→ PropertyPath 多级路径
  ├→ 属性值继承
  └→ 集合通知一致性修复

Phase 3 — 框架完整性 (P2)
─────────────────────
  ├→ 值优先级系统
  ├→ 元数据系统
  ├→ 只读属性
  ├→ 附加属性
  └→ MultiBinding

Phase 4 — 高级特性 (P3)
─────────────────────
  ├→ 路由事件（需 UI 树）
  ├→ 样式与触发器（需值优先级）
  └→ 线程安全模型
```

> **核心建议：** PortableMVVM 的设计目标是"轻量级跨平台 MVVM"，不需要复制 WPF 的全部能力。P0 和 P1 是任何生产级 MVVM 框架的基础能力，建议优先实现。P2 和 P3 根据实际使用场景按需引入——如果只是控制台/移动端的 MVVM，可能永远不需要路由事件和样式系统。
