namespace QSoft.ETW;

// Attach 發生在讀取 ETL 標頭之前；首次回呼時標頭已可使用。
internal sealed class DeferredTimeGrid(TimeSpan bucket)
{
    private TimeGrid? _grid;
    private string? _error;

    public TimeGrid? TryGet(EtlReadResult result)
    {
        if (_grid is not null || _error is not null)
            return _grid;
        try
        {
            _grid = TimeGrid.FromResult(result, bucket);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            _error = $"無法建立時間格線：{ex.Message}";
        }
        return _grid;
    }

    public TimeGrid Require(EtlReadResult result) =>
        TryGet(result) ?? throw new InvalidOperationException(_error);
}
