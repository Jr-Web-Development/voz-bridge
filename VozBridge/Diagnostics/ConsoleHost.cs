using System.Text;
using VozBridge.Input;

namespace VozBridge.Diagnostics;

/// <summary>Anexa o console do processo pai (ou cria um) para os modos de teste de um WinExe.</summary>
public static class ConsoleHost
{
    private static bool _initialized;

    public static void Ensure()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        if (!NativeMethods.AttachConsole(NativeMethods.ATTACH_PARENT_PROCESS))
        {
            NativeMethods.AllocConsole();
        }

        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        try
        {
            // Só em console real: quando a saída é redirecionada, os bytes UTF-8 já passam direto.
            if (!Console.IsOutputRedirected)
            {
                Console.OutputEncoding = encoding;
            }
        }
        catch (Exception ex) when (ex is IOException or PlatformNotSupportedException or System.Security.SecurityException)
        {
            // sem console real; o log em arquivo permanece correto
        }

        try
        {
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), encoding) { AutoFlush = true });
            Console.SetError(new StreamWriter(Console.OpenStandardError(), encoding) { AutoFlush = true });
        }
        catch (IOException)
        {
            // Sem console disponível: os logs em arquivo continuam válidos.
        }
    }
}
