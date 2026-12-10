using VozBridge.App;
using VozBridge.Diagnostics;

namespace VozBridge;

internal static class Program
{
    internal const string SingleInstanceMutexName = "VozBridge.SingleInstance";

    [STAThread]
    private static int Main(string[] args)
    {
        // Antes de qualquer uso do sherpa-onnx: sem isso o Windows carrega a ORT 1.17 do System32.
        Stt.SherpaLocalProvider.PreloadOnnxRuntime();
        // Sem isso, notebook U-series pode rodar em modo de eficiência e o decode cai pela metade.
        App.ProcessTuning.Apply();

        if (TestModes.TryRun(args, out var exitCode))
        {
            return exitCode;
        }

        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var isNew);
        if (!isNew)
        {
            Log.Info("Segunda instância bloqueada pelo mutex de instância única; encerrando.");
            return 0;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // Exceção em callback de UI sem tratamento encerra o processo (foi o que fechou o app).
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Error("Exceção na thread de UI", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error("Exceção não tratada", e.ExceptionObject as Exception);

        try
        {
            Application.Run(new TrayApplicationContext());
        }
        catch (Exception ex)
        {
            Log.Error("Falha fatal na aplicação", ex);
            MessageBox.Show(
                $"VozBridge encerrou com erro: {ex.Message}",
                "VozBridge",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return 1;
        }

        return 0;
    }
}
