<#
.SYNOPSIS
    Read-only compatibility probe for ClawHub on third-party handhelds (e.g. OneXPlayer G3E).
    Collects hardware, display/VRR/EDID, sensor/auto-rotate, sleep/power, HID LED/DXGI, and XInput/Desktop data.
#>
[CmdletBinding()]
param(
    [string]$OutFile
)

$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'

$stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
$baseDir = if ($PSScriptRoot) { $PSScriptRoot } else { [Environment]::GetFolderPath('Desktop') }
if (-not $OutFile) {
    $OutFile = Join-Path $baseDir "ClawHub-Compat_${env:COMPUTERNAME}_${stamp}.txt"
}

$log = New-Object System.Collections.Generic.List[string]
$summary = New-Object System.Collections.Generic.List[string]

function Add-Line {
    param([string]$Text = '')
    $log.Add($Text)
}

function Add-Section {
    param([string]$Title)
    Add-Line ''
    Add-Line ('=' * 78)
    Add-Line "[$Title]"
    Add-Line ('=' * 78)
}

function Add-Sub {
    param([string]$Title)
    Add-Line ''
    Add-Line "--- $Title ---"
}

function Run-Cmd {
    param([string]$File, [string[]]$Arguments)
    try {
        $txt = (& $File @Arguments 2>&1 | Out-String).TrimEnd()
        return [pscustomobject]@{
            ExitCode = $LASTEXITCODE
            StdOut   = $txt
            StdErr   = ''
        }
    }
    catch {
        return [pscustomobject]@{
            ExitCode = -1
            StdOut   = ''
            StdErr   = $_.Exception.Message
        }
    }
}

# Load native Win32 / HID / XInput / DXGI helpers (strict C# 5 for PowerShell 5.1)
if (-not ([System.Management.Automation.PSTypeName]'ClawCompatProbe').Type) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class ClawCompatProbe
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public uint dmFields;
        public int dmPositionX, dmPositionY;
        public uint dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XINPUT_GAMEPAD
    {
        public ushort wButtons;
        public byte bLeftTrigger, bRightTrigger;
        public short sThumbLX, sThumbLY, sThumbRX, sThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XINPUT_STATE
    {
        public uint dwPacketNumber;
        public XINPUT_GAMEPAD Gamepad;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XINPUT_VIBRATION
    {
        public ushort wLeftMotorSpeed, wRightMotorSpeed;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XINPUT_CAPABILITIES
    {
        public byte Type, SubType;
        public ushort Flags;
        public XINPUT_GAMEPAD Gamepad;
        public XINPUT_VIBRATION Vibration;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HIDD_ATTRIBUTES
    {
        public int Size;
        public ushort VendorID, ProductID, VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HIDP_CAPS
    {
        public ushort Usage, UsagePage;
        public ushort InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices;
        public ushort NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int left, top, right, bottom; }

    [ComImport, Guid("D5120AA3-46BA-44C5-822D-CA8092C1FC72")]
    private class FrameworkInputPane { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("5752238B-24F0-495A-82F1-2FD593056796")]
    private interface IFrameworkInputPane
    {
        void Advise([MarshalAs(UnmanagedType.IUnknown)] object pHandler, out uint pdwCookie);
        void AdviseWithHWND(IntPtr hwnd, [MarshalAs(UnmanagedType.IUnknown)] object pHandler, out uint pdwCookie);
        void Unadvise(uint dwCookie);
        void Location(out RECT prcInputPaneScreenLocation);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int EnumDisplaySettings(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode);

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint dwUserIndex, out XINPUT_STATE pState);

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetCapabilities(uint dwUserIndex, uint dwFlags, out XINPUT_CAPABILITIES pCapabilities);

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll")]
    private static extern bool HidD_GetAttributes(IntPtr hidDeviceObject, ref HIDD_ATTRIBUTES attributes);

    [DllImport("hid.dll")]
    private static extern bool HidD_GetPreparsedData(IntPtr hidDeviceObject, out IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

    [DllImport("hid.dll", CharSet = CharSet.Unicode)]
    private static extern bool HidD_GetProductString(IntPtr hidDeviceObject, StringBuilder buffer, int bufferLength);

    [DllImport("hid.dll", CharSet = CharSet.Unicode)]
    private static extern bool HidD_GetManufacturerString(IntPtr hidDeviceObject, StringBuilder buffer, int bufferLength);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData, int deviceInterfaceDetailDataSize, out int requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string lpszClass, string lpszWindow);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    public static string[] GetDisplayModes(string deviceName)
    {
        var list = new List<string>();
        var dm = new DEVMODE();
        dm.dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODE));
        if (EnumDisplaySettings(deviceName, -1, ref dm) != 0)
        {
            list.Add(string.Format("CURRENT: {0}x{1} @ {2}Hz ({3}bpp, ori={4})",
                dm.dmPelsWidth, dm.dmPelsHeight, dm.dmDisplayFrequency, dm.dmBitsPerPel, dm.dmDisplayOrientation));
        }
        var seen = new HashSet<string>();
        for (int i = 0; ; i++)
        {
            dm = new DEVMODE();
            dm.dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODE));
            if (EnumDisplaySettings(deviceName, i, ref dm) == 0) break;
            string key = string.Format("{0}x{1} @ {2}Hz ({3}bpp)",
                dm.dmPelsWidth, dm.dmPelsHeight, dm.dmDisplayFrequency, dm.dmBitsPerPel);
            if (seen.Add(key)) list.Add("MODE: " + key);
        }
        return list.ToArray();
    }

    public static string[] ProbeXInput()
    {
        var list = new List<string>();
        for (uint i = 0; i < 4; i++)
        {
            XINPUT_STATE st;
            uint rc = XInputGetState(i, out st);
            if (rc == 0)
            {
                XINPUT_CAPABILITIES caps;
                uint crc = XInputGetCapabilities(i, 0, out caps);
                list.Add(string.Format("Slot {0}: CONNECTED pkt={1} btns=0x{2:X4} capsRc={3} type={4} sub={5} flags=0x{6:X4} vib=({7},{8})",
                    i, st.dwPacketNumber, st.Gamepad.wButtons, crc, caps.Type, caps.SubType, caps.Flags,
                    caps.Vibration.wLeftMotorSpeed, caps.Vibration.wRightMotorSpeed));
            }
            else
            {
                list.Add(string.Format("Slot {0}: not connected (rc={1})", i, rc));
            }
        }
        return list.ToArray();
    }

    public static string[] EnumerateHidDevices()
    {
        var list = new List<string>();
        Guid hidGuid;
        HidD_GetHidGuid(out hidGuid);
        IntPtr info = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, 0x12); // PRESENT | DEVICEINTERFACE
        if (info == new IntPtr(-1)) return new string[] { "SetupDiGetClassDevs failed" };
        try
        {
            var data = new SP_DEVICE_INTERFACE_DATA();
            data.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
            for (uint idx = 0; SetupDiEnumDeviceInterfaces(info, IntPtr.Zero, ref hidGuid, idx, ref data); idx++)
            {
                int req = 0;
                SetupDiGetDeviceInterfaceDetail(info, ref data, IntPtr.Zero, 0, out req, IntPtr.Zero);
                if (req <= 4) continue;
                IntPtr buf = Marshal.AllocHGlobal(req);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(info, ref data, buf, req, out req, IntPtr.Zero)) continue;
                    string path = Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4));
                    IntPtr h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                    string infoStr = path;
                    if (h != new IntPtr(-1))
                    {
                        try
                        {
                            var attr = new HIDD_ATTRIBUTES();
                            attr.Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
                            bool hasAttr = HidD_GetAttributes(h, ref attr);

                            var mfg = new StringBuilder(128);
                            var prod = new StringBuilder(128);
                            HidD_GetManufacturerString(h, mfg, mfg.Capacity);
                            HidD_GetProductString(h, prod, prod.Capacity);

                            string capsStr = "caps=n/a";
                            IntPtr pp;
                            if (HidD_GetPreparsedData(h, out pp))
                            {
                                try
                                {
                                    HIDP_CAPS caps;
                                    if (HidP_GetCaps(pp, out caps) > 0)
                                    {
                                        capsStr = string.Format("UsagePage=0x{0:X4} Usage=0x{1:X4} In={2} Out={3} Feat={4}",
                                            caps.UsagePage, caps.Usage, caps.InputReportByteLength, caps.OutputReportByteLength, caps.FeatureReportByteLength);
                                    }
                                }
                                finally { HidD_FreePreparsedData(pp); }
                            }

                            if (hasAttr)
                            {
                                infoStr = string.Format("VID=0x{0:X4} PID=0x{1:X4} Ver=0x{2:X4} | {3} | Mfg='{4}' Prod='{5}' | {6}",
                                    attr.VendorID, attr.ProductID, attr.VersionNumber, capsStr, mfg.ToString().Trim(), prod.ToString().Trim(), path);
                            }
                        }
                        finally { CloseHandle(h); }
                    }
                    else
                    {
                        infoStr = "OPEN_FAILED(err=" + Marshal.GetLastWin32Error() + ") | " + path;
                    }
                    list.Add(infoStr);
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(info); }
        return list.ToArray();
    }

    public static string ProbeDesktopAndTouchKeyboard()
    {
        var sb = new StringBuilder();
        IntPtr shell = GetShellWindow();
        IntPtr progman = FindWindow("Progman", null);
        sb.AppendLine("GetShellWindow: 0x" + shell.ToString("X"));
        sb.AppendLine("FindWindow(Progman): 0x" + progman.ToString("X"));
        IntPtr worker = IntPtr.Zero;
        IntPtr defViewWorker = IntPtr.Zero;
        while ((worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
        {
            IntPtr dv = FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (dv != IntPtr.Zero) { defViewWorker = worker; break; }
        }
        IntPtr defViewProgman = progman != IntPtr.Zero ? FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) : IntPtr.Zero;
        sb.AppendLine("Progman->SHELLDLL_DefView: 0x" + defViewProgman.ToString("X"));
        sb.AppendLine("WorkerW->SHELLDLL_DefView: 0x" + defViewWorker.ToString("X"));

        try
        {
            var fip = (IFrameworkInputPane)new FrameworkInputPane();
            RECT r;
            fip.Location(out r);
            sb.AppendLine(string.Format("IFrameworkInputPane.Location: OK ({0},{1},{2},{3})", r.left, r.top, r.right, r.bottom));
        }
        catch (Exception ex)
        {
            sb.AppendLine("IFrameworkInputPane.Location: FAIL (" + ex.Message + ")");
        }
        return sb.ToString().TrimEnd();
    }
}
'@
}

# ============================================================================
# 1. SYSTEM, HARDWARE, OS & .NET RUNTIME
# ============================================================================
Add-Section '1. SYSTEM, HARDWARE, OS & RUNTIME'
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
Add-Line "Timestamp       : $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz')"
Add-Line "ComputerName    : $env:COMPUTERNAME"
Add-Line "UserName        : $env:USERNAME (Admin=$isAdmin)"

$cs = Get-CimInstance Win32_ComputerSystem -ErrorAction SilentlyContinue
$csp = Get-CimInstance Win32_ComputerSystemProduct -ErrorAction SilentlyContinue
$bios = Get-CimInstance Win32_BIOS -ErrorAction SilentlyContinue
$os = Get-CimInstance Win32_OperatingSystem -ErrorAction SilentlyContinue
$cpu = Get-CimInstance Win32_Processor -ErrorAction SilentlyContinue
$gpus = Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue

Add-Line "Manufacturer    : $($cs.Manufacturer)"
Add-Line "Model           : $($cs.Model) | SKU=$($cs.SystemSKUNumber) | Product=$($csp.Name) / $($csp.Version)"
Add-Line "BIOS            : $($bios.SMBIOSBIOSVersion) ($($bios.ReleaseDate))"
Add-Line "OS              : $($os.Caption) $($os.Version) Build $($os.BuildNumber) ($($os.OSArchitecture))"
Add-Line "PowerShell      : $($PSVersionTable.PSVersion)"
foreach ($c in $cpu) {
    Add-Line "CPU             : $($c.Name) ($($c.NumberOfCores)C/$($c.NumberOfLogicalProcessors)T)"
}

$gpuVendor = 'Unknown'
foreach ($g in $gpus) {
    Add-Line "GPU             : $($g.Name) | Compat=$($g.AdapterCompatibility) | Drv=$($g.DriverVersion) | Hz=$($g.CurrentRefreshRate) ($($g.MinRefreshRate)-$($g.MaxRefreshRate)) | PnP=$($g.PNPDeviceID)"
    if ($g.AdapterCompatibility -match 'Intel' -or $g.PNPDeviceID -match 'VEN_8086') { $gpuVendor = 'Intel' }
    elseif ($g.AdapterCompatibility -match 'AMD|Advanced Micro' -or $g.PNPDeviceID -match 'VEN_1002') { $gpuVendor = 'AMD' }
    elseif ($g.AdapterCompatibility -match 'NVIDIA' -or $g.PNPDeviceID -match 'VEN_10DE') { $gpuVendor = 'NVIDIA' }
}

$dotnetDesktopDir = Join-Path $env:ProgramFiles 'dotnet\shared\Microsoft.WindowsDesktop.App'
$hasNet10 = $false
if (Test-Path $dotnetDesktopDir) {
    $vers = Get-ChildItem $dotnetDesktopDir -Directory | Select-Object -ExpandProperty Name
    Add-Line ".NET Desktop    : $($vers -join ', ')"
    if ($vers | Where-Object { $_ -like '10.*' }) { $hasNet10 = $true }
} else {
    Add-Line ".NET Desktop    : not found at $dotnetDesktopDir"
}
$summary.Add("System: $($cs.Manufacturer) $($cs.Model) | GPU=$gpuVendor | .NET10=$hasNet10")

# ============================================================================
# 2. DISPLAY, VRR, EDID, COLOR PROFILE & AUTO-ROTATE (TAB 0)
# ============================================================================
Add-Section '2. DISPLAY, VRR, EDID, COLOR PROFILE & AUTO-ROTATE (TAB 0)'

Add-Sub 'WmiMonitorID & Enum\DISPLAY'
$monitors = Get-CimInstance -Namespace root\wmi -ClassName WmiMonitorID -ErrorAction SilentlyContinue
$edidOk = $false
foreach ($m in $monitors) {
    $mfg = ([char[]]($m.ManufacturerName | Where-Object { $_ -ne 0 })) -join ''
    $prod = ([char[]]($m.ProductCodeID | Where-Object { $_ -ne 0 })) -join ''
    $friendly = ([char[]]($m.UserFriendlyName | Where-Object { $_ -ne 0 })) -join ''
    Add-Line "Monitor         : Instance=$($m.InstanceName) Active=$($m.Active) Mfg=$mfg Prod=$prod Name='$friendly'"

    $instTrim = $m.InstanceName -replace '_0$', ''
    $dpKey = "HKLM:\SYSTEM\CurrentControlSet\Enum\$instTrim\Device Parameters"
    if (Test-Path $dpKey) {
        $props = Get-ItemProperty $dpKey -ErrorAction SilentlyContinue
        $hasEdid = $null -ne $props.EDID
        $hasOverride = $null -ne $props.EDID_OVERRIDE
        Add-Line "Registry        : $dpKey | EDID=$hasEdid | EDID_OVERRIDE=$hasOverride"
        if ($m.Active -and $hasEdid) { $edidOk = $true }
        if ($hasEdid) {
            $e = [byte[]]$props.EDID
            if ($e.Length -ge 128) {
                $hActive = $e[56] -bor (($e[58] -band 0xF0) -shl 4)
                $hBlank  = $e[57] -bor (($e[58] -band 0x0F) -shl 8)
                $vActive = $e[59] -bor (($e[61] -band 0xF0) -shl 4)
                $vBlank  = $e[60] -bor (($e[61] -band 0x0F) -shl 8)
                $pclk    = ([int]$e[54] -bor ([int]$e[55] -shl 8)) * 10000.0
                $hz      = if (($hActive + $hBlank) -gt 0 -and ($vActive + $vBlank) -gt 0) {
                    [math]::Round($pclk / (($hActive + $hBlank) * ($vActive + $vBlank)), 2)
                } else { 0 }
                Add-Line "EDID DTD0       : ${hActive}x${vActive} @ ${hz}Hz (PClk=$([int]($pclk/1000))kHz, HTotal=$($hActive+$hBlank), VTotal=$($vActive+$vBlank), ExtBlocks=$($e[126]))"
            }
            $hex = ($e | ForEach-Object { $_.ToString('X2') }) -join ' '
            Add-Line "EDID Raw ($($e.Length)B) : $hex"
        }
        if ($hasOverride) {
            $eo = [byte[]]$props.EDID_OVERRIDE
            $hexO = ($eo | ForEach-Object { $_.ToString('X2') }) -join ' '
            Add-Line "EDID_OVERRIDE   : $hexO"
        }
    }
}

Add-Sub 'Display Modes (Primary Screen)'
Add-Type -AssemblyName System.Windows.Forms -ErrorAction SilentlyContinue
$primDev = try { [System.Windows.Forms.Screen]::PrimaryScreen.DeviceName } catch { $null }
Add-Line "PrimaryDevice   : $primDev"
foreach ($modeLine in [ClawCompatProbe]::GetDisplayModes($primDev)) {
    Add-Line $modeLine
}

Add-Sub 'Intel ControlLib / VRR Check'
$ctrlPaths = @(
    "$env:SystemRoot\System32\ControlLib.dll",
    "$env:SystemRoot\SysWOW64\ControlLib.dll"
)
$ctrlFound = @()
foreach ($cp in $ctrlPaths) {
    if (Test-Path $cp) { $ctrlFound += $cp }
}
if ($ctrlFound.Count -eq 0) {
    $drvFound = Get-ChildItem "$env:SystemRoot\System32\DriverStore\FileRepository" -Filter 'ControlLib.dll' -Recurse -ErrorAction SilentlyContinue | Select-Object -First 3 -ExpandProperty FullName
    if ($drvFound) { $ctrlFound += $drvFound }
}
Add-Line "ControlLib.dll  : $(if ($ctrlFound.Count) { $ctrlFound -join '; ' } else { 'NOT FOUND' })"
Add-Line "ArcSync Support : $(if ($gpuVendor -eq 'Intel' -and $ctrlFound.Count -gt 0) { 'LIKELY SUPPORTED (Intel + ControlLib)' } else { "UNSUPPORTED (GPU=$gpuVendor; Intel Arc Sync requires Intel GPU + ControlLib)" })"

Add-Sub 'Color Profiles'
$icmDir = "$env:SystemRoot\System32\spool\drivers\color"
$icms = Get-ChildItem $icmDir -Filter '*.icm' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name
Add-Line "ICM Files       : $(if ($icms) { ($icms | Select-Object -First 15) -join ', ' } else { 'none' })"

Add-Sub 'Auto-Rotate & Orientation Sensors'
$arKey = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AutoRotation'
if (Test-Path $arKey) {
    $ar = Get-ItemProperty $arKey -ErrorAction SilentlyContinue
    Add-Line "AutoRotation Reg: Enable=$($ar.Enable) SlateEnable=$($ar.SlateEnable) SensorPresent=$($ar.SensorPresent) LastOrientation=$($ar.LastOrientation)"
} else {
    Add-Line "AutoRotation Reg: key missing"
}
$sensors = Get-PnpDevice -Class Sensor -ErrorAction SilentlyContinue
if ($sensors) {
    foreach ($s in $sensors) { Add-Line "PnP Sensor      : $($s.Status) | $($s.FriendlyName) | $($s.InstanceId)" }
} else {
    Add-Line "PnP Sensor      : none found"
}
$winrtSensorOk = $false
try {
    $sosType = [Windows.Devices.Sensors.SimpleOrientationSensor, Windows.Devices.Sensors, ContentType = WindowsRuntime]
    $sos = $sosType::GetDefault()
    if ($null -ne $sos) {
        $ori = $sos.GetCurrentOrientation()
        Add-Line "WinRT SimpleOri : AVAILABLE (current=$ori)"
        $winrtSensorOk = $true
    } else {
        Add-Line "WinRT SimpleOri : GetDefault() returned null"
    }
}
catch {
    Add-Line "WinRT SimpleOri : ERROR ($($_.Exception.Message))"
}

$summary.Add("Tab0 Display/VRR: ArcSync=$(if ($gpuVendor -eq 'Intel' -and $ctrlFound.Count -gt 0) {'OK'} else {'NO ('+$gpuVendor+')'}), EDID=$edidOk, AutoRotateSensor=$winrtSensorOk")

# ============================================================================
# 3. SLEEP & POWER (TAB 1)
# ============================================================================
Add-Section '3. SLEEP & POWER (TAB 1)'

$pwrReg = Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Power' -ErrorAction SilentlyContinue
Add-Line "HibernateEnabled: $($pwrReg.HibernateEnabled)"
$hiberboot = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' -ErrorAction SilentlyContinue).HiberbootEnabled
Add-Line "HiberbootEnabled: $hiberboot"

Add-Sub 'powercfg /a'
$pa = Run-Cmd 'powercfg.exe' @('/a')
Add-Line $pa.StdOut
$paAvail = ($pa.StdOut -split 'недоступны|not available')[0]
$hasS0 = $paAvail -match 'S0'
$hasS3 = $paAvail -match 'S3'
$hasHib = $paAvail -match 'Hibernate|Гибернация'

Add-Sub 'powercfg /getactivescheme'
Add-Line (Run-Cmd 'powercfg.exe' @('/getactivescheme')).StdOut

Add-Sub 'powercfg /q SCHEME_CURRENT SUB_SLEEP'
Add-Line (Run-Cmd 'powercfg.exe' @('/q', 'SCHEME_CURRENT', 'SUB_SLEEP')).StdOut

Add-Sub 'powercfg /q SCHEME_CURRENT SUB_BUTTONS'
Add-Line (Run-Cmd 'powercfg.exe' @('/q', 'SCHEME_CURRENT', 'SUB_BUTTONS')).StdOut

Add-Sub 'Wake Sources (wake_armed / waketimers / tasks)'
Add-Line "wake_armed:"
Add-Line (Run-Cmd 'powercfg.exe' @('/devicequery', 'wake_armed')).StdOut
Add-Line "waketimers:"
$wt = Run-Cmd 'powercfg.exe' @('/waketimers')
Add-Line $(if ($wt.StdOut) { $wt.StdOut } else { $wt.StdErr })
$wakeTasks = Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.Settings.WakeToRun }
Add-Line "WakeToRun Tasks : $(if ($wakeTasks) { ($wakeTasks | ForEach-Object { $_.TaskPath + $_.TaskName }) -join '; ' } else { 'none' })"

Add-Sub 'Recent Sleep/Wake Events (Kernel-Power 506/507/42 & Power-Troubleshooter 1)'
$events = Get-WinEvent -FilterHashtable @{ LogName = 'System'; Id = 506, 507, 42, 1 } -MaxEvents 10 -ErrorAction SilentlyContinue |
    Where-Object { $_.ProviderName -in @('Microsoft-Windows-Kernel-Power', 'Microsoft-Windows-Power-Troubleshooter') }
if ($events) {
    foreach ($ev in $events) {
        $msgOneLine = ($ev.Message -replace '\s+', ' ').Trim()
        if ($msgOneLine.Length -gt 180) { $msgOneLine = $msgOneLine.Substring(0, 180) + '...' }
        Add-Line "$($ev.TimeCreated.ToString('yyyy-MM-dd HH:mm:ss')) | $($ev.ProviderName) ID=$($ev.Id) | $msgOneLine"
    }
} else {
    Add-Line 'No recent sleep/wake events found'
}
$summary.Add("Tab1 Sleep/Power: S0=$hasS0, S3=$hasS3, Hibernate=$($pwrReg.HibernateEnabled -eq 1)")

# ============================================================================
# 4. AMBILIGHT: HID LEDS, DXGI & BATTERY (TAB 2)
# ============================================================================
Add-Section '4. AMBILIGHT: HID LEDS, DXGI & BATTERY (TAB 2)'

Add-Sub 'HID Device Interfaces (VID/PID & UsagePage/Usage)'
$hidLines = [ClawCompatProbe]::EnumerateHidDevices()
$clawHid = $false
$vendorHids = New-Object System.Collections.Generic.List[string]
foreach ($hl in $hidLines) {
    Add-Line $hl
    if ($hl -match 'VID=0x0DB0' -and ($hl -match 'PID=0x1901' -or $hl -match 'PID=0x1902')) { $clawHid = $true }
    if ($hl -match 'UsagePage=0xFF' -or $hl -match 'VID=0x1A86' -or $hl -match 'VID=0x2F24' -or $hl -match 'VID=0x0483' -or $hl -match 'VID=0x2DC8' -or $hl -match 'OneX|RGB|LED') {
        $vendorHids.Add($hl)
    }
}

Add-Sub 'Vendor / RGB Candidate HIDs (Summary)'
if ($vendorHids.Count -gt 0) {
    foreach ($vh in $vendorHids) { Add-Line $vh }
} else {
    Add-Line 'No obvious vendor UsagePage=0xFFxx HIDs matched'
}

Add-Sub 'Battery Status'
$bats = Get-CimInstance Win32_Battery -ErrorAction SilentlyContinue
if ($bats) {
    foreach ($b in $bats) {
        Add-Line "Battery         : $($b.Name) | Status=$($b.BatteryStatus) | Charge=$($b.EstimatedChargeRemaining)%"
    }
} else {
    Add-Line 'No Win32_Battery found'
}
$summary.Add("Tab2 Ambilight: ClawLedHID=$clawHid (MSI Claw protocol), VendorCandidates=$($vendorHids.Count)")

# ============================================================================
# 5. INPUT, XINPUT, DESKTOP & EXISTING SOFTWARE (TAB 3)
# ============================================================================
Add-Section '5. INPUT, XINPUT, DESKTOP & SOFTWARE (TAB 3)'

Add-Sub 'XInput Slots (0..3)'
$xLines = [ClawCompatProbe]::ProbeXInput()
$xConnected = 0
foreach ($xl in $xLines) {
    Add-Line $xl
    if ($xl -match 'CONNECTED') { $xConnected++ }
}

Add-Sub 'Desktop Windows & Touch Keyboard COM'
Add-Line ([ClawCompatProbe]::ProbeDesktopAndTouchKeyboard())

Add-Sub 'Running Handheld / Conflicting Processes'
$watchProcs = @('OneXConsole', 'HandheldCompanion', 'LosslessScaling', 'RTSS', 'MSICenterM', 'ArcSyncSwitch', 'ClawAmbilight', 'ClawSleep', 'kbdhaptic', 'ClawHub')
$running = Get-Process -ErrorAction SilentlyContinue | Where-Object { $p = $_.ProcessName; $watchProcs | Where-Object { $p -like "*$_*" } }
if ($running) {
    foreach ($rp in $running) {
        Add-Line "Process         : $($rp.ProcessName) (PID=$($rp.Id), Path=$($rp.Path))"
    }
} else {
    Add-Line 'None of watched handheld processes are currently running'
}

$summary.Add("Tab3 Input: XInputConnected=$xConnected, Desktop/TouchKbd probed")

# ============================================================================
# 6. FULL DEVICE CONFIGURATION (FOR ADAPTATION)
# ============================================================================
Add-Section '6. FULL DEVICE CONFIGURATION (FOR ADAPTATION)'

Add-Sub 'ICM Color Profile Associations'
foreach ($root in @('HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ICM\ProfileAssociations\Display', 'HKCU:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ICM\ProfileAssociations\Display')) {
    if (Test-Path $root) {
        Get-ChildItem $root -ErrorAction SilentlyContinue | ForEach-Object {
            $p = Get-ItemProperty $_.PSPath -ErrorAction SilentlyContinue
            Add-Line "$($_.PSChildName) : Profile=$($p.ICMProfile) UsePerUser=$($p.UsePerUserProfiles)"
        }
    }
}

Add-Sub 'All PnP Entities (Full HardwareID, Service & Driver)'
$entities = Get-CimInstance Win32_PnPEntity -ErrorAction SilentlyContinue |
    Sort-Object PNPClass, Name
foreach ($ent in $entities) {
    $hw = if ($ent.HardwareID) { ($ent.HardwareID | Select-Object -First 3) -join '; ' } else { '' }
    Add-Line "$($ent.PNPClass) | $($ent.Status) | $($ent.Name) | Mfg=$($ent.Manufacturer) | Svc=$($ent.Service) | ID=$($ent.PNPDeviceID) | HW=[$hw]"
}

Add-Sub 'Third-Party Signed Drivers (Win32_PnPSignedDriver)'
$drivers = Get-CimInstance Win32_PnPSignedDriver -ErrorAction SilentlyContinue |
    Where-Object { $_.DriverProviderName -and $_.DriverProviderName -ne 'Microsoft' } |
    Sort-Object DeviceClass, DeviceName
foreach ($dr in $drivers) {
    Add-Line "$($dr.DeviceClass) | $($dr.DeviceName) | Prov=$($dr.DriverProviderName) | Ver=$($dr.DriverVersion) | Inf=$($dr.InfName) | ID=$($dr.DeviceID)"
}

Add-Sub 'Vendor / ACPI WMI Classes (root\wmi)'
$wmiClasses = Get-CimClass -Namespace root\wmi -ErrorAction SilentlyContinue |
    Where-Object { $_.CimClassName -notmatch '^(Win32_|CIM_|__)' } |
    Select-Object -ExpandProperty CimClassName |
    Sort-Object
Add-Line ($wmiClasses -join ', ')

Add-Sub 'Audio, Network & Storage'
foreach ($sd in (Get-CimInstance Win32_SoundDevice -ErrorAction SilentlyContinue)) {
    Add-Line "Audio   : $($sd.Name) | Mfg=$($sd.Manufacturer) | Status=$($sd.Status) | ID=$($sd.PNPDeviceID)"
}
foreach ($na in (Get-NetAdapter -ErrorAction SilentlyContinue)) {
    Add-Line "Net     : $($na.Name) | $($na.InterfaceDescription) | Status=$($na.Status) | Link=$($na.LinkSpeed) | Drv=$($na.DriverVersion)"
}
foreach ($pd in (Get-PhysicalDisk -ErrorAction SilentlyContinue)) {
    $gb = [math]::Round($pd.Size / 1GB, 1)
    Add-Line "Disk    : $($pd.FriendlyName) | $($pd.MediaType) | Bus=$($pd.BusType) | ${gb}GB"
}

Add-Sub 'All Power Schemes & Processor Subsettings'
Add-Line (Run-Cmd 'powercfg.exe' @('/list')).StdOut
Add-Line (Run-Cmd 'powercfg.exe' @('/q', 'SCHEME_CURRENT', 'SUB_PROCESSOR')).StdOut

Add-Sub 'Third-Party / Hardware Services'
$svcs = Get-CimInstance Win32_Service -ErrorAction SilentlyContinue |
    Where-Object { $_.PathName -and $_.PathName -notmatch '^C:\\Windows\\system32\\svchost\.exe' } |
    Sort-Object Name
foreach ($sv in $svcs) {
    Add-Line "$($sv.State) ($($sv.StartMode)) | $($sv.Name) | $($sv.DisplayName) | $($sv.PathName)"
}

Add-Sub 'Non-Microsoft Scheduled Tasks'
$tasks = Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.TaskPath -notlike '\Microsoft\*' } | Sort-Object TaskPath, TaskName
foreach ($t in $tasks) {
    $act = ($t.Actions | ForEach-Object { "$($_.Execute) $($_.Arguments)".Trim() }) -join '; '
    Add-Line "$($t.State) | $($t.TaskPath)$($t.TaskName) | WakeToRun=$($t.Settings.WakeToRun) | $act"
}

# ============================================================================
# SUMMARY & SAVE
# ============================================================================
Add-Section 'COMPATIBILITY SUMMARY'
foreach ($s in $summary) { Add-Line $s }

$utf8Bom = New-Object System.Text.UTF8Encoding($true)
[System.IO.File]::WriteAllLines($OutFile, $log, $utf8Bom)

Write-Host ''
Write-Host '=== ClawHub Compatibility Probe Summary ===' -ForegroundColor Cyan
foreach ($s in $summary) { Write-Host "  $s" }
Write-Host ''
Write-Host "Full log saved to: $OutFile" -ForegroundColor Green
