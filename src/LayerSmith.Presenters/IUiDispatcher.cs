namespace LayerSmith.Presenters;

/// <summary>把工作切回畫面執行緒；測試以同步實作取代。</summary>
public interface IUiDispatcher
{
    void Post(Action action);
}
