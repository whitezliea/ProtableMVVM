using System.Collections.Specialized;
using PortableMVVM.Core;

namespace PortableMVVM.Collection;
// 可观察集合基类 , 提供集合变更通知机制
public class DataCollectionBase : ModelBase, INotifyPropertyChanged
{
    private string classType;

    private NotifyCollectionChangedEventHandler? collectionChanged;

    private List<object> dataList = new ();

    public event NotifyCollectionChangedEventHandler? CollectionChanged
    {
        add
        {
            collectionChanged += value;
        }
        remove
        {
            collectionChanged -= value;
        }
    }

    public DataCollectionBase()
    {
        this.classType = this.GetType().FullName ?? "Unknown";
    }

    public List<object> DataList
    {
        get
        {
            return this.dataList;
        }
        set
        {
            SetProperty(ref this.dataList, value);
        }
    }

    public object? GetModel(int index)
    {
        object? item = null;
        if (index < this.dataList.Count)
        {
            item = this.dataList[index];
        }
        return item;
    }

    public void AddModel(object item)
    {
        this.dataList.Add(item);
    }

    public int ModelSize
    {
        get {return this.dataList.Count;}
    }

    public void InsertModel(int index, object item, bool sendEvent = true)
    {
        this.dataList.Insert(index, item);
        if (sendEvent)
        {
             Logger.Log("Raise CollectionChanged, Insert");
            NotifyCollectionChangedEventArgs arg = new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, item,index);
            RaiseCollectionChanged(arg);
        }
    }

    public void RemoveModel(int index, bool sendEvent=true,int needAni = 0)
    {
        if (index <0 || index >= this.dataList.Count)
        {
            return ;
        }
        if (sendEvent)
        {
            Logger.Log("Raise CollectionChanged, Remove");
            object obj = this.dataList[index];
            NotifyCollectionChangedEventArgs arg = new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, obj, index);
            RaiseCollectionChanged(arg);
        }
        this.dataList.RemoveAt(index);
    }

    public void MoveModel(int oldIndex, int newIndex)
    {
        if (oldIndex <0 || oldIndex > this.ModelSize || newIndex <0 || newIndex > this.ModelSize)
        {
            return;
        }

        object oldItem = this.GetModel(oldIndex)!;
        this.dataList.RemoveAt(oldIndex);
        this.dataList.Insert(newIndex, oldItem);
        
        NotifyCollectionChangedEventArgs arg = new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Move,oldItem,newIndex,oldIndex);
        RaiseCollectionChanged(arg);
    }

    public void ClearAll()
    {
        this.dataList.Clear();
    }

    public List<object> GetDataList()
    {
        return this.dataList;
    }

    public void RaiseCollectionChanged(NotifyCollectionChangedEventArgs eventArgs)
    {
        Logger.Log("Raise CollectionChanged, NotifyCollectionChangedEventArgs");
        if (this.collectionChanged != null)
        {
            Logger.Log("RaiseCollectionChanged, Invoke callback.");
            try
            {
                this.collectionChanged.Invoke(this,eventArgs);
            }
            catch (Exception ex)
            {
                Logger.Log(ex.Message);
            }
        }
    }
}
