using System;
using System.Runtime.InteropServices;

namespace DeskHud
{
    /// <summary>
    /// NVIDIA 显卡指标，走驱动自带的 nvml.dll（随驱动安装在 System32）。
    /// 只读第一个设备（笔记本上的独立显卡）；没有 NVIDIA 卡时 Read 返回 false。
    /// </summary>
    static class GpuStats
    {
        [StructLayout(LayoutKind.Sequential)]
        struct NVML_UTILIZATION
        {
            public uint gpu;
            public uint memory;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct NVML_MEMORY
        {
            public ulong total;
            public ulong free;
            public ulong used;
        }

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlInit_v2();
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlInit();
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlShutdown();
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlDeviceGetHandleByIndex(uint index, out IntPtr device);
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out NVML_UTILIZATION utilization);
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out NVML_MEMORY memory);
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensorType, out uint temperature);
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint power);
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlDeviceGetFanSpeed(IntPtr device, out uint speed);

        static bool _tried;
        static bool _ok;
        static IntPtr _device;

        public static bool IsAvailable
        {
            get { return EnsureInit(); }
        }

        static bool EnsureInit()
        {
            if (_tried) return _ok;
            _tried = true;
            try
            {
                int rc;
                try { rc = nvmlInit_v2(); }
                catch (EntryPointNotFoundException) { rc = nvmlInit(); }
                if (rc != 0) return false;

                try { rc = nvmlDeviceGetHandleByIndex_v2(0, out _device); }
                catch (EntryPointNotFoundException) { rc = nvmlDeviceGetHandleByIndex(0, out _device); }
                if (rc != 0)
                {
                    nvmlShutdown();
                    return false;
                }
                _ok = true;
            }
            catch
            {
                _ok = false;
            }
            return _ok;
        }

        public static bool Read(out double gpuPct, out double usedGb, out double totalGb, out double tempC,
                                out double powerW, out int fanPct)
        {
            gpuPct = 0;
            usedGb = 0;
            totalGb = 0;
            tempC = -1;
            powerW = 0;
            fanPct = -1;

            if (!EnsureInit()) return false;

            var util = new NVML_UTILIZATION();
            if (nvmlDeviceGetUtilizationRates(_device, out util) == 0) gpuPct = util.gpu;

            var mem = new NVML_MEMORY();
            if (nvmlDeviceGetMemoryInfo(_device, out mem) == 0 && mem.total > 0)
            {
                usedGb = mem.used / 1073741824.0;
                totalGb = mem.total / 1073741824.0;
            }

            uint temp;
            if (nvmlDeviceGetTemperature(_device, 0, out temp) == 0) tempC = temp;

            uint power;
            if (nvmlDeviceGetPowerUsage(_device, out power) == 0) powerW = power / 1000.0;

            uint fan;
            if (nvmlDeviceGetFanSpeed(_device, out fan) == 0) fanPct = (int)fan;

            return true;
        }
    }
}
