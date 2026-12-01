using System.Runtime.InteropServices;

namespace VozBridge.App;

/// <summary>
/// Evita que o Windows trate o app de bandeja como "eficiência" (EcoQoS) em notebooks U-series:
/// com execução acelerada desligada, o decode do modelo pode cair para metade da velocidade.
/// Também sobe a prioridade para AboveNormal.
/// </summary>
public static class ProcessTuning
{
    private const uint ABOVE_NORMAL_PRIORITY_CLASS = 0x00008000;
    private const int ProcessPowerThrottling = 4;
    private const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetPriorityClass(IntPtr hProcess, uint dwPriorityClass);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(
        IntPtr hProcess,
        int processInformationClass,
        ref PROCESS_POWER_THROTTLING_STATE processInformation,
        uint processInformationSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    public static void Apply()
    {
        try
        {
            var process = GetCurrentProcess();

            var priority = SetPriorityClass(process, ABOVE_NORMAL_PRIORITY_CLASS);
            Diagnostics.Log.Info($"Prioridade do processo: AboveNormal = {priority}");

            var state = new PROCESS_POWER_THROTTLING_STATE
            {
                Version = 1,
                ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
                StateMask = 0, // 0 = não limitar a velocidade de execução (desliga o EcoQoS)
            };

            var tuned = SetProcessInformation(
                process,
                ProcessPowerThrottling,
                ref state,
                (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());

            Diagnostics.Log.Info(
                $"Power throttling desativado (EcoQoS off) = {tuned}"
                + (tuned ? "" : $"; erro Win32={Marshal.GetLastWin32Error()}"));
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao ajustar prioridade/power throttling", ex);
        }
    }
}
