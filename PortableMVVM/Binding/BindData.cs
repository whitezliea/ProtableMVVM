using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using PortableMVVM.Core;

namespace PortableMVVM.Binding;
// 手动绑定辅助类

/// <summary>
///  数据绑定辅助类，手动管理属性绑定关系
/// </summary>

internal class BindData : IDisposable
{
    public delegate void PropertyChangeHdl (int propertyType, PropertyInfo? propertyInfo, ModelBase vm);

    private Dictionary<int, string> bindListMap;

    private ModelBase? viewModel = null;

    private PropertyChangeHdl? onPropertyChangeCB = null;

    public BindData()
    {
        bindListMap = new();
    }

    public BindData(PropertyChangeHdl propertyChangeCB)
    {
        bindListMap = new();
        this.onPropertyChangeCB = propertyChangeCB;
    }

    public void Dispose()
    {
        clearBindData();
        if (this.viewModel != null)
        {
            this.viewModel.PropertyChanged -= onVMPropertyChanged;
        }
    }

    public void AddBindData(int propertyType, ModelBase vm ,string _VMPropertyName)
    {
        if (this.viewModel == null)
        {
            this.viewModel = vm;
            this.viewModel.PropertyChanged += onVMPropertyChanged;
        }
        else
        {
            if (this.viewModel.Equals(vm) == false)
            {
                this.viewModel.PropertyChanged -= onVMPropertyChanged;

                this.viewModel = vm;
                this.viewModel.PropertyChanged += onVMPropertyChanged;
            }
        }

        ModelBase.Logger.Log($"propertyType = {propertyType}, _VMPropertyName = {_VMPropertyName}");
        if (this.bindListMap.ContainsKey(propertyType))
        {
            this.bindListMap.Remove(propertyType);
        }
        this.bindListMap.Add(propertyType, _VMPropertyName);

        updatePropertyField(_VMPropertyName, this.viewModel);
    }


    private void updatePropertyField(string VMPropertyName, ModelBase _viewModel)
    {
        int propertyType = -1;
        propertyType = this.GetBindSrcProperty(VMPropertyName);
        ModelBase.Logger.Log($"binding, propertyType = {propertyType} , VMPropertyName = {VMPropertyName}");

        //获取绑定目标值
        global::System.Type type = _viewModel.GetType();

        PropertyInfo? propertyInfo = null;
        propertyInfo = type.GetRuntimeProperty(VMPropertyName);
        
        //INVOKE
        ModelBase.Logger.Log("Invoke Callback that the widget set");
        this.onPropertyChangeCB?.Invoke(propertyType, propertyInfo, this.viewModel!);
    }

    /// <summary>
    /// 添加绑定映射关系（不订阅事件，仅保存映射）
    /// </summary>
    public void AddBindData(int propertyType, string _VMPropertyName)
    {
        ModelBase.Logger.Log($"binding, propertyType = {propertyType} , _VMPropertyName = {_VMPropertyName}");
        if (this.bindListMap.ContainsKey(propertyType))
        {
            this.bindListMap.Remove(propertyType);
        }
        this.bindListMap.Add(propertyType, _VMPropertyName);
    }

    private void onVMPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        ModelBase.Logger.Log("e.PropertyName => "+e.PropertyName);
        updatePropertyField(e.PropertyName, this.viewModel!);
    }

    public bool IsBindType (int propertyType)
    {
        bool flag = false;
        if (this.bindListMap.ContainsKey(propertyType))
        {
            flag = true;
        }
        return flag;
    }

    public bool IsBindProperty(string propertyName)
    {
        bool flag = false;
        if (this.bindListMap.ContainsValue(propertyName))
        {
            flag = true;
        }

        return flag;
    }

    /// <summary>
    /// 根据 ViewModel 属性获取绑定的属性类型
    /// </summary>
    /// <param name="target"></param>
    /// <returns></returns>
    public int GetBindSrcProperty(string target)
    {
        int key = 1;
        foreach (KeyValuePair<int,string> kvp in this.bindListMap)
        {
            ModelBase.Logger.Log($"[BindData@getBindSrcProperty] key {kvp.Key} , vlaue = {kvp.Value}");
            if (kvp.Value.Equals(target))
            {
                ModelBase.Logger.Log($"[BindData@getBindSrcProperty] key {kvp.Key} , vlaue = {kvp.Value}");
                key = kvp.Key;
            }
        }
        if (key == -1)
        {
            ModelBase.Logger.Log("not bind");
        }
        return key;
    }

    public void DelBindData(int propertyType)
    {
        ModelBase.Logger.Log($"propertyType = {propertyType}");
        if (this.bindListMap.ContainsKey(propertyType))
        {
            this.bindListMap.Remove(propertyType);
        }
    }

    private void clearBindData()
    {
        bindListMap.Clear();
    }
}