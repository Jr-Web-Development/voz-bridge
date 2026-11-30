namespace VozBridge.App;

/// <summary>
/// Marshaling para a thread de UI antes de <c>Application.Run</c> instalar o
/// <see cref="WindowsFormsSynchronizationContext"/>: usa um Control oculto + BeginInvoke.
/// </summary>
public sealed class UiDispatcher
{
    private readonly Control _marshal;

    public UiDispatcher()
    {
        _marshal = new Control { Visible = false };
        _ = _marshal.Handle; // força a criação do handle na thread atual
    }

    public bool IsUiThread
    {
        get
        {
            try
            {
                return !_marshal.InvokeRequired;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }
    }

    public void Post(Action action)
    {
        if (action is null)
        {
            return;
        }

        try
        {
            if (_marshal.IsDisposed)
            {
                return;
            }

            if (_marshal.InvokeRequired)
            {
                _marshal.BeginInvoke(action);
            }
            else
            {
                action();
            }
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            Diagnostics.Log.Error("Dispatcher de UI indisponível", ex);
        }
    }

    /// <summary>Libera o handle oculto no encerramento, depois dos callbacks pendentes.</summary>
    public void Dispose()
    {
        try
        {
            _marshal.Dispose();
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao descartar o dispatcher de UI", ex);
        }
    }
}
