namespace VozBridge.App;

public enum DictationState
{
    Disabled,
    Connecting,
    Active,
    ConnectionError,
    AwaitingInsertion,
}

/// <summary>Strings e prioridade de status exibidos na bandeja.</summary>
public static class StatusPresenter
{
    public static string Describe(DictationState state) => state switch
    {
        DictationState.Connecting => "Conectando…",
        DictationState.Active => "Ditado ativo",
        DictationState.ConnectionError => "Erro de conexão",
        DictationState.AwaitingInsertion => "Texto aguardando inserção",
        _ => "Ditado desativado",
    };

    /// <summary>ConnectionError &gt; fila &gt; Connecting &gt; Active &gt; Disabled.</summary>
    public static DictationState Effective(DictationState state, int pendingCount)
    {
        if (state == DictationState.ConnectionError)
        {
            return DictationState.ConnectionError;
        }

        if (pendingCount > 0)
        {
            return DictationState.AwaitingInsertion;
        }

        return state switch
        {
            DictationState.AwaitingInsertion => DictationState.Disabled,
            _ => state,
        };
    }

    public static string Tooltip(string status)
    {
        var text = $"VozBridge — {status}";
        return text.Length <= 63 ? text : text[..63];
    }
}
