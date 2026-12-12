// =====================================================================================
//  DXRotator
//  Copyright (c) 2026 Jürgen Häfele (DL4SDW)
//
//  This program is free software: you can redistribute it and/or modify it under the
//  terms of the GNU General Public License as published by the Free Software Foundation,
//  either version 3 of the License, or (at your option) any later version.
//
//  This program is distributed in the hope that it will be useful, but WITHOUT ANY
//  WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A
//  PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
//  You should have received a copy of the GNU General Public License along with this
//  program. If not, see <https://www.gnu.org/licenses/>.
// =====================================================================================

// -------------------------------------------------------------------------------------
//  Status bar of the DX Rotator Controller
// -------------------------------------------------------------------------------------
// Currently implemented functions:
// - Transceiver control via DXLab and N1MM+ (N1MM+ only for frequency changes)
// - Band change
// - Setting the operating mode through a menu (right click on the mode)
// - Tune function for DXLAB; right click switches to transmit, a click switches back to RX
// - Indicator shown while a connection to N1MM+ or DXLab exists
// - Menu for spot selection
// - Function keys for CW and phone
// - The status bar docks automatically below the map and adapts to the width of the map
//
// Spot selection works and is saved, so the last settings are restored on the next start.
// A double click on a spot changes the frequency.
//
// The CW keyer is integrated and working. The speed is set with the mouse wheel while
// the mouse is over one of the CW buttons.
//
// With a DXLAB connection the state of the CMD and SpotCollector connections is shown.
//
// Direct CW keyer: a right click on the first function key toggles it through a context
// menu. When it is enabled, an extra line appears below the existing widget. While
// typing, the previous word is sent as soon as a space is entered. The typed text is
// shown in red and turns green once the characters have been transmitted; as long as
// the text is still red it can be edited.
//
// Rotating overwrite buffer as known from CW terminals: the text does not scroll to the
// right endlessly, the cursor jumps back to the start while the other half of the text
// stays visible for orientation.
//
// Integration of the voice keyer. The keyer plays wave files; the file for a function
// button is assigned through a file dialog.
// -------------------------------------------------------------------------------------

using System;
using System.Drawing;
using System.Net;
using System.Net.Sockets;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Net.Http;
using System.Media;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Timers;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DXRotator.Widget
{
    public partial class StatusWidgetForm : Form
    {
        // ==================== CONFIGURABLE SETTINGS ====================
        public string CommanderHost { get; set; } = "127.0.0.1";
        public int CommanderPort { get; set; } = 52002;
        public int UdpListenPort { get; set; } = 12060;
        public int N1mmSendPort { get; set; } = 13064;

        // ==================== LINK TO DXRotator ====================
        // Both windows run inside one process. The spot filter is no longer sent to a
        // second program via WM_COPYDATA; it is reported to the main window as an
        // event instead.
        public event Action<string> SpotFilterChanged;

        // Takes over the hardware settings from the shared config.ini when the user
        // changes them in the main window.
        public void ApplyHardwareSettings(string winKeyerPort, int soundCardId)
        {
            widgetSoundCardId = soundCardId;

            if (!string.IsNullOrWhiteSpace(winKeyerPort) &&
                !string.Equals(winKeyerPort, widgetWinKeyerPort, StringComparison.OrdinalIgnoreCase))
            {
                widgetWinKeyerPort = winKeyerPort;
                InitializeWinKeyerAtStartup();
            }
        }

        // Called when a spot has been selected in the main window.
        public void ShowSpotFrequency(double freqMHz)
        {
            if (!(freqMHz > 0)) return;

            txtFrequency.Text = freqMHz.ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
            SendFrequencyToActiveApp(freqMHz);
            LogMessage($"Spot-Frequenz: {freqMHz:F3} MHz");
        }

        // Take over the filter information from the main window and only display it
        // (the filter itself is stored by the main window).
        public void ApplySpotFilter(string filterString)
        {
            if (string.IsNullOrWhiteSpace(filterString)) return;

            string[] parts = filterString.Split('|');
            lastFilterMode = parts[0].Trim().ToUpperInvariant();
            selectedCustomBands.Clear();

            if (parts.Length > 1 && lastFilterMode == "LIST")
            {
                foreach (string band in parts[1].Split(','))
                {
                    string b = band.Trim();
                    if (b.Length > 0) selectedCustomBands.Add(b);
                }
            }

            UpdateFilterLabel();
            LogMessage($"Filter vom Hauptfenster: {filterString}");
        }

        private void UpdateFilterLabel()
        {
            if (lastFilterMode == "LIST")
            {
                if (selectedCustomBands.Count == 0)
                    lblClusterFilter.Text = "Spots\n[Keine]";
                else if (selectedCustomBands.Count <= 2)
                    lblClusterFilter.Text = "Spots\n" + string.Join(",", selectedCustomBands);
                else
                    lblClusterFilter.Text = $"Spots\nList ({selectedCustomBands.Count})";
            }
            else
            {
                lblClusterFilter.Text = $"Spots\n{lastFilterMode}";
            }
        }

        // Number of waveOut devices, used for the device listing in the debug log
        [DllImport("winmm.dll", SetLastError = true)]
        private static extern uint waveOutGetNumDevs();

        [DllImport("winmm.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern int waveOutGetDevCaps(IntPtr uDeviceID, ref WAVEOUTCAPS pwoc, int cbwoc);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct WAVEOUTCAPS
        {
            public ushort wMid;
            public ushort wPid;
            public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szPname;
            public uint dwFormats;
            public ushort wChannels;
            public ushort wReserved1;
            public uint dwSupport;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wp, IntPtr lp);
        private const int WM_SETREDRAW = 0x000B;

        private void SuspendDrawing(Control control) { SendMessage(control.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero); }
        private void ResumeDrawing(Control control) { SendMessage(control.Handle, WM_SETREDRAW, new IntPtr(1), IntPtr.Zero); control.Refresh(); }


        private UdpClient udpListener;
        private Thread listenThread;
        private bool isListening = false;

        private TransceiverController _controller;
        private RadioInfo _currentRadioInfo = new RadioInfo();

        private TextBox txtLog;
        private TextBox txtFrequency;
        private Button btnSendCmd;
        private Button btnSendN1MM;
        private Button btnTune;

        private Button btnBandUp;
        private Button btnBandDown;

        private bool tuneActive = false;
        private double savedFreqMHz = 0;
        private string savedMode = "";

        private System.Windows.Forms.Timer tuneTimer;

        private TransparentPanel pnlStatus;
        private Label lblFreq;
        private Label lblMode;
        private Label lblTxRx;
        private Label lblSource;

        private bool hasActiveConnection = false;
        private ContextMenuStrip menuModeSelection;

        private const int WM_NCHITTEST = 0x84;
        private const int HTCAPTION = 0x2;

        private Label lblClusterFilter;
        private ContextMenuStrip menuClusterSelection;
        private List<string> selectedCustomBands = new List<string>();

        private string lastFilterMode = "ALL";

        private Button[] btnFuncKeys = new Button[6];
        private FunctionKeyConfig[] funcKeyConfigs = new FunctionKeyConfig[6];
        private FunctionKeyConfig[] cwKeyConfigs = new FunctionKeyConfig[6];
        private FunctionKeyConfig[] phoneKeyConfigs = new FunctionKeyConfig[6];

        // --- Base path: always the directory of the running EXE ---
        private static readonly string ProgramDir = AppDomain.CurrentDomain.BaseDirectory;

        // Relative file names are resolved in the program directory,
        // absolute paths stay unchanged.
        private static string ProgramFile(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
                return fileName;

            return Path.IsPathRooted(fileName)
                ? fileName
                : Path.Combine(ProgramDir, fileName);
        }

        // Note: all settings live in the shared config.ini
        // (see ConfigIni). Separate files no longer exist.

        // Keyer

        // new
        private WinKeyerController _wkController;
        //

        private string widgetWinKeyerPort = "COM3"; // default fallbacks
        private int widgetSoundCardId = -1;

        // PTT control: VOX, COM port (RTS/DTR), rigctl server or DXLab Commander
        private string pttMode = "VOX";
        private string pttPort = "";
        private string pttLine = "RTS";
        private bool pttInverted = false;
        private string pttHost = "127.0.0.1";
        private int pttRigctlPort = 4532;
        private SerialPort pttSerialPort;
        private readonly object pttLock = new object();
        private bool pttIsActive = false;
        private bool isClosing = false;
        private int currentWpm = 25; // default starting speed in WPM
        private ToolTip wpmToolTip = new ToolTip();
        private ConcurrentQueue<string> voiceQueue = new ConcurrentQueue<string>();
        private bool isVoiceProcessing = false;
        private readonly object voiceLock = new object();

        // CAT control: automatic detection through N1MM+/DXLab packets, or a
        // rigctl server. In rigctl mode the poller below owns the radio state.
        private string catMode = "AUTO";
        private string catHost = "127.0.0.1";
        private int catRigctlPort = 4532;
        private RigctlController _rigctlController;
        private Thread catPollThread;
        private volatile bool catPolling = false;

        private bool IsCatRigctl =>
            string.Equals(catMode, "RIGCTL", StringComparison.OrdinalIgnoreCase);
        // --- DXLab detailed status ---
        private bool spotCollectorEnabled = false;
        private string spotCollectorHost = "127.0.0.1";
        private int spotCollectorPort = 9991; // default port of the SpotCollector web server
        private bool isSpotCollectorOnline = false;
        private static readonly HttpClient _httpClient = new HttpClient { Timeout = TimeSpan.FromMilliseconds(1500) };
        private DateTime lastScCheckTime = DateTime.MinValue;
        private DateTime lastScSuccessTime = DateTime.UtcNow; // remembers the last real online state
        private DateTime lastScCheck = DateTime.MinValue;
        private bool lastScResult = false;
        private DateTime lastUdpPacketReceived = DateTime.MinValue;
        private readonly TimeSpan connectionTimeout = TimeSpan.FromSeconds(15); // 15 seconds
        private ClusterFilterState previousFilterState = new ClusterFilterState();

        // --- Variables for the direct CW keyer ---
        private ContextMenuStrip menuCwButton1;
        private RichTextBox rtbDirectCw;
        private bool isDirectCwVisible = false;
        private int lastSentCharIndex = 0; // marks up to which position the text is already green
        private System.Windows.Forms.Timer cwPlaybackTimer; // simulates / tracks the transmission of the characters
        private Panel pnlCwBorder;
        private Label lblWpm;
        private Button btnAbortCw;

        // Constants for the buffer behaviour
        private const int MAX_CHARS = 60;
        private const int HALF_CHARS = 30;
        private const int CLEAR_TRIGGER = 25;

        private char[] _buffer = new char[MAX_CHARS];
        private int _currentCursorPos = 0;

        // NAudio voice keyer
        private IWavePlayer waveOut;
        private WaveStream audioReader;
        private VolumeSampleProvider volumeProvider;
        private readonly ManualResetEventSlim playbackFinished = new ManualResetEventSlim(false);
        private TimeSpan lastVoiceDuration = TimeSpan.Zero;
        private readonly object audioLock = new object();
        private int voiceVolume = 50;   // 0 - 100 %
        private ToolTip volumeToolTip = new ToolTip();

        public StatusWidgetForm()
        {
            try
            {
                InitializeComponent();
                this.ShowInTaskbar = false;
                this.FormBorderStyle = FormBorderStyle.None;
                LoadHardwareSettingsFromSharedIni();
                SetupFormControls();
                this.Load += Form1_Load;
                _wkController = new WinKeyerController();
                InitializeWinKeyerAtStartup();
                DebugSoundDevices();

                if (lblSource != null)
                {
                    lblSource.Paint += lblSource_Paint;
                }

                UpdateRigDisplay(0, "");
                _controller = new TransceiverController(CommanderHost, CommanderPort, N1mmSendPort);
                _controller.OnLogMessage += (s, msg) => LogMessage(msg);

                _rigctlController = new RigctlController(catHost, catRigctlPort);
                _rigctlController.OnLogMessage += (s, msg) => LogMessage(msg);

                tuneTimer = new System.Windows.Forms.Timer { Interval = 60000 };
                tuneTimer.Tick += TuneTimer_Tick;

                // === Connection watchdog timer ===
                System.Windows.Forms.Timer connectionWatchdog = new System.Windows.Forms.Timer
                {
                    Interval = 3000
                };
                connectionWatchdog.Tick += ConnectionWatchdog_Tick;
                connectionWatchdog.Start();

                // The main window takes care of the positioning.

                for (int i = 0; i < 6; i++)
                {
                    cwKeyConfigs[i] = new FunctionKeyConfig { Caption = $"F{i + 1}", TextOrPath = "" };
                    phoneKeyConfigs[i] = new FunctionKeyConfig { Caption = $"F{i + 1}", TextOrPath = "" };
                }

                LoadFunctionKeysFromIni();

                // Safety check for the button array
                if (btnFuncKeys != null)
                {
                    for (int i = 0; i < btnFuncKeys.Length; i++)
                    {
                        if (btnFuncKeys[i] != null)
                        {
                            btnFuncKeys[i].MouseWheel += FuncButton_MouseWheel;
                        }
                    }
                }

                // ====================== TABLELAYOUT FOR STATUS + DIRECT CW ======================
                TableLayoutPanel tlpLayout = new TableLayoutPanel
                {
                    Name = "tlpMain",
                    Dock = DockStyle.Fill,
                    RowCount = 2,
                    ColumnCount = 1,
                    BackColor = Color.Black
                };

                tlpLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
                tlpLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 0f));

                if (pnlStatus != null)
                {
                    pnlStatus.Dock = DockStyle.Fill;
                    tlpLayout.Controls.Add(pnlStatus, 0, 0);
                }

                // ====================== DIRECT CW FRAME PANEL ======================

                pnlCwBorder = new Panel
                {
                    Name = "pnlCwBorder",
                    Dock = DockStyle.Fill,
                    BackColor = Color.Gray,
                    Padding = new Padding(2),
                    Visible = false
                };

                rtbDirectCw = new RichTextBox
                {
                    Name = "rtbDirectCw",
                    Dock = DockStyle.Fill,
                    BackColor = Color.Black,
                    ForeColor = Color.Red,
                    Font = new Font("Courier New", 12, FontStyle.Bold),
                    Multiline = false,
                    BorderStyle = BorderStyle.None
                };
                // WPM display
                lblWpm = new Label
                {
                    Text = "24 WPM",
                    ForeColor = Color.Yellow,
                    BackColor = Color.FromArgb(40, 40, 40),
                    Font = new Font("Consolas", 10, FontStyle.Bold),
                    TextAlign = ContentAlignment.MiddleCenter,
                    Width = 75,
                    Height = 22,
                    Margin = new Padding(0, 2, 6, 0)
                };

                // Abort button
                btnAbortCw = new Button
                {
                    Text = "ABBRUCH",
                    BackColor = Color.DarkRed,
                    ForeColor = Color.White,
                    Font = new Font("Consolas", 9, FontStyle.Bold),
                    Width = 85,
                    Height = 22,
                    FlatStyle = FlatStyle.Flat,
                    Margin = new Padding(0, 2, 0, 0)
                };
                btnAbortCw.Click += BtnAbortCw_Click;

                // Panel for the controls on the right
              
                FlowLayoutPanel pnlRightControls = new FlowLayoutPanel
                {
                    Name = "pnlRightControls",
                    // IMPORTANT: DockStyle.None instead of DockStyle.Right so we can set the height ourselves!
                    Dock = DockStyle.None,
                    Width = 176, // 75 (WPM) + 6 (spacing) + 85 (button) + 10 (buffer)
                    Height = 26, // exactly the height of the controls plus a minimal buffer
                    FlowDirection = FlowDirection.LeftToRight,
                    WrapContents = false, // prevents the button from wrapping to the next line when space is tight
                    BackColor = Color.FromArgb(30, 30, 30),
                    Margin = new Padding(0),
                    Padding = new Padding(0)
                };

                pnlRightControls.Controls.Add(lblWpm);
                pnlRightControls.Controls.Add(btnAbortCw);

                // rtbDirectCw takes the rest (Dock.None because we compute it in the resize handler)
                rtbDirectCw.Dock = DockStyle.None;
                rtbDirectCw.Height = 20; // the character height you want for the box

                pnlCwBorder.Controls.Clear();
                pnlCwBorder.Controls.Add(rtbDirectCw);
                pnlCwBorder.Controls.Add(pnlRightControls);
              

                _buffer = new string(' ', MAX_CHARS).ToCharArray();
                _currentCursorPos = 0;
                lastSentCharIndex = 0;

                rtbDirectCw.Text = new string(_buffer);
                rtbDirectCw.SelectionStart = 0;
                rtbDirectCw.SelectionLength = 0;

                rtbDirectCw.KeyPress += rtbDirectCw_KeyPress;
                rtbDirectCw.KeyUp += rtbDirectCw_KeyUp;
                rtbDirectCw.KeyDown += rtbDirectCw_KeyDown;

                pnlCwBorder.MouseEnter += (s, e) => rtbDirectCw.Focus();

                lblWpm.MouseWheel += FuncButton_MouseWheel;




                pnlCwBorder.Resize += (s, e) =>
                {
                    if (pnlCwBorder != null)
                    {
                        int abstandRechts = 6;
                        int abstandLinks = 6;

                        // 1. Position the right control panel (WPM + abort)
                        if (pnlRightControls != null)
                        {
                            // Push it all the way to the right minus the desired margin
                            pnlRightControls.Left = pnlCwBorder.ClientSize.Width - pnlRightControls.Width - abstandRechts;

                            // Centre it vertically inside the grey frame
                            int yControls = (pnlCwBorder.ClientSize.Height - pnlRightControls.Height) / 2;
                            pnlRightControls.Top = Math.Max(0, yControls);
                        }

                        // 2. Position the left input line (RichTextBox)
                        if (rtbDirectCw != null)
                        {
                            rtbDirectCw.Left = abstandLinks;
                            // Compute the width: total width minus the right panel minus the margins
                            rtbDirectCw.Width = pnlCwBorder.ClientSize.Width - pnlRightControls.Width - abstandLinks - abstandRechts - 6;

                            // Centre it vertically
                            int yRtb = (pnlCwBorder.ClientSize.Height - rtbDirectCw.Height) / 2;
                            rtbDirectCw.Top = Math.Max(0, yRtb);
                        }
                    }
                };

                pnlCwBorder.Controls.Add(rtbDirectCw);
                tlpLayout.Controls.Add(pnlCwBorder, 0, 1);

                this.Controls.Clear();
                this.Controls.Add(tlpLayout);

                cwPlaybackTimer = new System.Windows.Forms.Timer();
                cwPlaybackTimer.Tick += CwPlaybackTimer_Tick;

                wpmToolTip.InitialDelay = 0;
                wpmToolTip.ReshowDelay = 0;
                wpmToolTip.AutomaticDelay = 0;

                // Voice volume tooltip
                volumeToolTip.InitialDelay = 0;
                volumeToolTip.ReshowDelay = 0;
                volumeToolTip.AutomaticDelay = 0;



                LoadFilterSetting();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Schwerer Fehler im Konstruktor:\n\n{ex.Message}\n\n{ex.StackTrace}", "Kritischer Fehler beim Start");
            }
        }
        private void Form1_Load(object sender, EventArgs e)
        {
   
        }

        private void InitializeWinKeyerAtStartup()
        {
            if (string.IsNullOrEmpty(widgetWinKeyerPort) ||
                widgetWinKeyerPort.Equals("NONE", StringComparison.OrdinalIgnoreCase))
            {
                System.Diagnostics.Debug.WriteLine("WinKeyer deaktiviert (NONE oder leer in INI)");
                currentWpm = 24; // internal fallback only
                return;
            }

            try
            {
                _wkController.SetPort(widgetWinKeyerPort);
                bool opened = _wkController.Open();

                if (!opened)
                {
                    System.Diagnostics.Debug.WriteLine("WinKeyer konnte nicht geöffnet werden.");
                    currentWpm = 24;
                    return;
                }

                // Delay for the Arduino / bootloader plus stabilisation
                Thread.Sleep(950);

                // Clear the buffer
                _wkController.SendRaw(new byte[] { 0x04 });
                Thread.Sleep(60);

                // === IMPORTANT: read only, do NOT set ===
                int readSpeed = _wkController.GetSpeed();

                if (readSpeed >= 5 && readSpeed <= 99)
                {
                    currentWpm = readSpeed;
                    System.Diagnostics.Debug.WriteLine($"WinKeyer-Geschwindigkeit erfolgreich ausgelesen: {currentWpm} WPM");
                }
                else
                {
                    // Fallback in case reading fails (e.g. with some clones)
                    currentWpm = 24;
                    System.Diagnostics.Debug.WriteLine("WinKeyer-Geschwindigkeit konnte nicht ausgelesen werden → Fallback 24 WPM");
                }

                // Update the UI immediately
                if (lblWpm != null)
                {
                    lblWpm.Text = $"{currentWpm} WPM";
                }

                System.Diagnostics.Debug.WriteLine($"WinKeyer erfolgreich gestartet auf {widgetWinKeyerPort} @ {currentWpm} WPM (ausgelesen)");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"WinKeyer Startup-Init Fehler: {ex.Message}");
                currentWpm = 24;
            }
        }
        private void BtnAbortCw_Click(object sender, EventArgs e)
        {
            // 1. Drain the queue and trigger a hardware reset through the controller
            if (_wkController != null)
            {
                _wkController.AbortTransmission();
            }

            // 2. Stop the direct CW GUI timer (if it is running)
            if (cwPlaybackTimer != null) cwPlaybackTimer.Stop();

            // 3. Reset the local text buffer of the form
            _currentCursorPos = 0;
            lastSentCharIndex = 0;
            if (_buffer != null)
            {
                // Loop instead of Array.Fill for .NET Framework
                for (int i = 0; i < _buffer.Length; i++)
                {
                    _buffer[i] = ' ';
                }
            }

            if (rtbDirectCw != null)
            {
                rtbDirectCw.Text = new string(_buffer);
                rtbDirectCw.SelectionStart = 0;
            }
        }

        private void DebugSpotCollectorStatus()
        {
       
            try
            {
                using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) })
                {
                    string url = $"http://{spotCollectorHost}:{spotCollectorPort}/spots";
                    var response = client.GetAsync(url).Result;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Fehler beim Test: {ex.Message}");
            }
        }
        private void RefreshAllColors()
        {
            if (rtbDirectCw == null) return;

            SuspendDrawing(rtbDirectCw);
            try
            {
                string text = new string(_buffer);
                rtbDirectCw.Text = text;

                // Transmitted text in green
                rtbDirectCw.Select(0, text.Length);
                rtbDirectCw.SelectionColor = Color.Lime;

                // Current word in red
                int unread = _currentCursorPos - lastSentCharIndex;
                if (unread > 0)
                {
                    rtbDirectCw.Select(lastSentCharIndex, unread);
                    rtbDirectCw.SelectionColor = Color.Red;
                }

                rtbDirectCw.SelectionStart = _currentCursorPos;
                rtbDirectCw.SelectionLength = 0;
            }
            finally
            {
                ResumeDrawing(rtbDirectCw);
            }
        }
        private bool IsSpotCollectorResponsiveCached()
        {
            if (!spotCollectorEnabled) return false;

            // Really check at most every 3 seconds
            if ((DateTime.Now - lastScCheck).TotalSeconds < 3)
                return lastScResult;

            lastScCheck = DateTime.Now;

            try
            {
                using (var client = new HttpClient { Timeout = TimeSpan.FromMilliseconds(400) })
                {
                    string host = spotCollectorHost.Trim().ToLower() == "localhost" ? "127.0.0.1" : spotCollectorHost;
                    string url = $"http://{host}:{spotCollectorPort}/spots";

                    using (var request = new HttpRequestMessage(HttpMethod.Head, url))
                    {
                        using (var response = client.SendAsync(request).Result)
                        {
                            lastScResult = response.IsSuccessStatusCode ||
                                          ((int)response.StatusCode >= 300 && (int)response.StatusCode < 500);
                        }
                    }
                }
            }
            catch
            {
                lastScResult = false;
            }

            return lastScResult;
        }


        private async void ConnectionWatchdog_Tick(object sender, EventArgs e)
        {
            // ==================== 1. CHECK: DXLAB COMMANDER (UDP) ====================
            // In rigctl mode the CAT poller owns the connection state, so the UDP
            // detection stays out of the way.
            if (!IsCatRigctl)
            {
                if (lastUdpPacketReceived != DateTime.MinValue)
                {
                    bool isActuallyConnected = (DateTime.Now - lastUdpPacketReceived) < connectionTimeout;

                    if (hasActiveConnection && !isActuallyConnected)
                    {
                        hasActiveConnection = false;
                        UpdateRigDisplay(0, "---");
                        SetClusterFilterToAllWhenNoConnection();
                    }
                }
                else
                {
                    // If no packet ever arrived, the Commander is definitely not active
                    hasActiveConnection = false;
                }
            }

            // ==================== 2. CHECK: SPOTCOLLECTOR (HTTP) ====================
            // This check now always runs, completely independent of the Commander!
            if (spotCollectorEnabled)
            {
                await CheckSpotCollectorStatusAsync();
            }
            else
            {
                isSpotCollectorOnline = false;
            }

            // ==================== 3. UPDATE THE UI ====================
            if (lblSource.InvokeRequired)
            {
                lblSource.Invoke(new Action(() => lblSource.Invalidate()));
            }
            else
            {
                lblSource.Invalidate();
            }
        }
        private void SetClusterFilterToAllWhenNoConnection()
        {
            if (lastFilterMode == "ALL") return;

            previousFilterState.Mode = lastFilterMode;
            previousFilterState.CustomBands = new List<string>(selectedCustomBands);

            lastFilterMode = "ALL";
            selectedCustomBands.Clear();

            lblClusterFilter.Text = "Spots\nAll";

            SendClusterFilterToMain("ALL");
            SaveFilterSetting("ALL");

            
        }
        private void RestorePreviousFilterAfterReconnect()
        {
            

            if (previousFilterState.Mode == "ALL" || _currentRadioInfo == null)
            {
               
                return;
            }

            lastFilterMode = previousFilterState.Mode;
            selectedCustomBands = new List<string>(previousFilterState.CustomBands);

            // Update the label
            if (lastFilterMode == "LIST" && selectedCustomBands.Count > 0)
            {
                lblClusterFilter.Text = selectedCustomBands.Count <= 2
                    ? $"Spots\n{string.Join(",", selectedCustomBands)}"
                    : $"Spots\nList ({selectedCustomBands.Count})";
            }
            else
            {
                lblClusterFilter.Text = $"Spots\n{lastFilterMode}";
            }

            // Send the filter
            if (lastFilterMode.StartsWith("BAND") && _currentRadioInfo.FrequencyMHz > 0)
            {
                SendClusterFilterWithFrequency(lastFilterMode, _currentRadioInfo.FrequencyMHz);
                SaveFilterSetting(lastFilterMode, _currentRadioInfo.FrequencyMHz);
            }
            else
            {
                SendClusterFilterToMain(lastFilterMode);
                SaveFilterSetting(lastFilterMode);
            }

            

            UpdateRigDisplay(_currentRadioInfo.FrequencyMHz, _currentRadioInfo.Mode);
        }
        private bool IsSpotCollectorResponsive()
        {
            if (!spotCollectorEnabled)
            {
               
                return false;
            }

            try
            {
                using (var client = new HttpClient { Timeout = TimeSpan.FromMilliseconds(800) })
                {
                    string host = spotCollectorHost.Trim().ToLower() == "localhost" ? "127.0.0.1" : spotCollectorHost;
                    string url = $"http://{host}:{spotCollectorPort}/spots";

                    

                    using (var request = new HttpRequestMessage(HttpMethod.Head, url))
                    {
                        using (var response = client.SendAsync(request).Result)
                        {
                            bool success = response.IsSuccessStatusCode ||
                                          ((int)response.StatusCode >= 300 && (int)response.StatusCode < 500);

                            
                            return success;
                        }
                    }
                }
            }
            catch (Exception)
            {
                return false;
            }
        }
        
        private Task CheckSpotCollectorStatusAsync()
        {
            if (!spotCollectorEnabled)
            {
                isSpotCollectorOnline = false;
                return Task.CompletedTask;
            }

          
            return Task.Run(() =>
            {
                try
                {
                    string host = spotCollectorHost.Trim().ToLower() == "localhost" ? "127.0.0.1" : spotCollectorHost;
                    string url = $"http://{host}:{spotCollectorPort}/spots";

                    var request = (HttpWebRequest)WebRequest.Create(url);
                    request.Method = "HEAD"; 
                    request.Timeout = 600;   

                    using (var response = (HttpWebResponse)request.GetResponse())
                    {
                        // If the server answers (whether 200, 302 or 401/403), it is alive!
                        isSpotCollectorOnline = ((int)response.StatusCode >= 200 && (int)response.StatusCode < 500);
                    }
                }
                catch (WebException ex)
                {
                    // Even if the server returns 404 Not Found or 403 Forbidden,
                    // the application is running! We only return false on timeout or connection refused.
                    if (ex.Response != null)
                    {
                        var statusCode = ((HttpWebResponse)ex.Response).StatusCode;
                        isSpotCollectorOnline = ((int)statusCode >= 200 && (int)statusCode < 500);
                    }
                    else
                    {
                        isSpotCollectorOnline = false;
                    }
                }
                catch (Exception)
                {
                    isSpotCollectorOnline = false;
                }
            });
        }

        private void ToggleDirectCwLine(object sender, EventArgs e)
        {
            isDirectCwVisible = !isDirectCwVisible;

            TableLayoutPanel tlp = this.Controls.OfType<TableLayoutPanel>()
                                               .FirstOrDefault(t => t.Name == "tlpMain");

            if (tlp == null) return;

            if (isDirectCwVisible)
            {
                int cwHeight = Math.Max(34, (int)(this.ClientSize.Height * 0.40));

                this.Height += cwHeight;

                tlp.RowStyles[1].SizeType = SizeType.Absolute;
                tlp.RowStyles[1].Height = cwHeight;

                pnlCwBorder.Visible = true;
                rtbDirectCw.Visible = true;

                tlp.PerformLayout();
                this.PerformLayout();

                rtbDirectCw.Focus();
                rtbDirectCw.SelectionStart = rtbDirectCw.Text.Length;

                if (menuCwButton1?.Items.Count > 1)
                    menuCwButton1.Items[1].Text = "Direkt-CW Zeile ausblenden";
            }
            else
            {
                int cwHeight = (int)tlp.RowStyles[1].Height;
                if (cwHeight < 20) cwHeight = 40;

                this.Height -= cwHeight;

                tlp.RowStyles[1].Height = 0;

                pnlCwBorder.Visible = false;
                rtbDirectCw.Visible = false;

                cwPlaybackTimer?.Stop();

                if (menuCwButton1?.Items.Count > 1)
                    menuCwButton1.Items[1].Text = "Direkt-CW Zeile einblenden";
            }
        }
        // Helper method (may have to be adapted to the former config logic)
        private void OpenKeyerConfig(int buttonIndex)
        {
            // This is where the old right-click code used to run before the rework
            MessageBox.Show($"Eingabe für Button F{buttonIndex + 1} aufgerufen.");
        }
        private void rtbDirectCw_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (rtbDirectCw == null) return;
            if (char.IsControl(e.KeyChar) && e.KeyChar != (char)Keys.Space) return;

            SuspendDrawing(rtbDirectCw);

            try
            {
                // 1. Clear trigger (middle)
                if (_currentCursorPos == CLEAR_TRIGGER && lastSentCharIndex > 0)
                {
                    for (int i = HALF_CHARS; i < MAX_CHARS; i++)
                        _buffer[i] = ' ';
                }

                // 2. Rotation
                if (_currentCursorPos >= MAX_CHARS)
                {
                    int fragmentLength = _currentCursorPos - lastSentCharIndex;

                    if (fragmentLength > 0)
                    {
                        char[] fragment = new char[fragmentLength];
                        Array.Copy(_buffer, lastSentCharIndex, fragment, 0, fragmentLength);

                        for (int i = 0; i < HALF_CHARS; i++)
                            _buffer[i] = ' ';

                        Array.Copy(fragment, 0, _buffer, 0, fragmentLength);

                        lastSentCharIndex = 0;
                        _currentCursorPos = fragmentLength;
                    }
                    else
                    {
                        for (int i = 0; i < MAX_CHARS; i++) _buffer[i] = ' ';
                        _currentCursorPos = 0;
                        lastSentCharIndex = 0;
                    }
                }

                // ====================== PROCESS THE CHARACTERS ======================
                bool isSpace = e.KeyChar == (char)Keys.Space;

                if (isSpace)
                {
                    _buffer[_currentCursorPos] = ' ';
                    _currentCursorPos++;

                    int length = _currentCursorPos - lastSentCharIndex;

                    if (length > 1)
                    {
                        string wordWithSpace = new string(_buffer, lastSentCharIndex, length);
                        SendWordToWinKeyer(wordWithSpace);   // send immediately
                    }

                    lastSentCharIndex = _currentCursorPos;
                }
                else
                {
                    _buffer[_currentCursorPos] = e.KeyChar;
                    _currentCursorPos++;
                }

                RefreshAllColors();
                e.Handled = true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"KeyPress Fehler: {ex.Message}");
            }
            finally
            {
                ResumeDrawing(rtbDirectCw);
            }
        }





        private void rtbDirectCw_KeyDown(object sender, KeyEventArgs e)
        {
            try
            {
                if (rtbDirectCw == null) return;

                if (e.KeyCode == Keys.Back)
                {
                    if (_currentCursorPos <= lastSentCharIndex)
                    {
                        e.SuppressKeyPress = true;
                        return;
                    }

                    if (_currentCursorPos > 0)
                    {
                        SuspendDrawing(rtbDirectCw);
                        _currentCursorPos--;
                        _buffer[_currentCursorPos] = ' ';

                        rtbDirectCw.Text = new string(_buffer);

                        // 1. Restore the previous green range
                        if (lastSentCharIndex > 0)
                        {
                            rtbDirectCw.Select(0, lastSentCharIndex);
                            rtbDirectCw.SelectionColor = Color.Lime;
                        }

                        // 2. Re-colour the remaining red range
                        int unreadLength = _currentCursorPos - lastSentCharIndex;
                        if (unreadLength > 0)
                        {
                            rtbDirectCw.Select(lastSentCharIndex, unreadLength);
                            rtbDirectCw.SelectionColor = Color.Red;
                        }

                        rtbDirectCw.SelectionStart = _currentCursorPos;
                        rtbDirectCw.SelectionLength = 0;
                        ResumeDrawing(rtbDirectCw);
                    }
                    RefreshAllColors();
                    e.SuppressKeyPress = true;
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    if (_currentCursorPos > lastSentCharIndex)
                    {
                        SuspendDrawing(rtbDirectCw);
                        for (int i = lastSentCharIndex; i < _currentCursorPos; i++)
                        {
                            _buffer[i] = ' ';
                        }
                        _currentCursorPos = lastSentCharIndex;

                        rtbDirectCw.Text = new string(_buffer);

                        // After ESC there is no red any more, so only restore the previous green
                        if (lastSentCharIndex > 0)
                        {
                            rtbDirectCw.Select(0, lastSentCharIndex);
                            rtbDirectCw.SelectionColor = Color.Lime;
                        }

                        rtbDirectCw.SelectionStart = _currentCursorPos;
                        rtbDirectCw.SelectionLength = 0;
                        ResumeDrawing(rtbDirectCw);
                        e.SuppressKeyPress = true;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Fehler in KeyDown: {ex.Message}");
            }
        }

        private void rtbDirectCw_KeyUp(object sender, KeyEventArgs e)
        {
            // This method is now completely EMPTY because sending and control happen
            // entirely in the more robust KeyPress and KeyDown events.
        }
        
        private void rtbDirectCw_TextChanged(object sender, EventArgs e)
        {
            // Extra safety: if the box is emptied completely (e.g. by backspace/delete)
            if (rtbDirectCw.Text.Length == 0)
            {
                lastSentCharIndex = 0;
                rtbDirectCw.SelectionColor = Color.Red;
            }
        }
        private void SendWordToWinKeyer(string word)
        {
            if (string.IsNullOrWhiteSpace(word)) return;

            if (!_wkController.IsConnected)
            {
                System.Diagnostics.Debug.WriteLine("Warnung: WinKeyer nicht verbunden.");
                return;
            }

            try
            {
                _wkController.SendDirectCW(word.TrimEnd() + " ");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Senden fehlgeschlagen: {ex.Message}");
            }
        }
        private void StartCwVisualTracking()
        {
            // Dynamic calculation of the character speed based on the current WPM
            // At 25 WPM an average character takes roughly 240 to 300 ms.
            int msPerChar = (int)(60000 / (currentWpm * 5)); // rough approximation per character including the space
            if (msPerChar < 50) msPerChar = 50;

            cwPlaybackTimer.Interval = msPerChar;
            cwPlaybackTimer.Start();
        }

        private void CwPlaybackTimer_Tick(object sender, EventArgs e)
        {
            if (lastSentCharIndex < rtbDirectCw.Text.Length)
            {
                // 1. Colour the next character green
                rtbDirectCw.Select(lastSentCharIndex, 1);
                rtbDirectCw.SelectionColor = Color.Lime;
                lastSentCharIndex++;

                // new
                rtbDirectCw.Invalidate();

                // Put the cursor back at the end so the user can keep typing
                rtbDirectCw.SelectionStart = rtbDirectCw.Text.Length;
                rtbDirectCw.SelectionLength = 0;
                rtbDirectCw.SelectionColor = Color.Red;

                // 2. Automatic clean-up (from the middle of the line onwards)
                // Assume the box holds about 40 characters. After 20 transmitted characters we trim.
                if (lastSentCharIndex > 20)
                {
                    // Keep the part that has not been sent yet
                    int selectionStartSave = rtbDirectCw.SelectionStart;

                    rtbDirectCw.Select(0, 10); // select the 10 oldest characters
                    rtbDirectCw.SelectedText = ""; // delete them

                    // Correct the indices
                    lastSentCharIndex -= 10;
                    rtbDirectCw.SelectionStart = Math.Max(0, selectionStartSave - 10);
                    rtbDirectCw.SelectionLength = 0;
                }
            }
            else
            {
                // Everything sent? Stop the timer and wait for a new word
                cwPlaybackTimer.Stop();
            }
        }


        // ==================== Save / load the filter ====================
        // The settings live in the shared config.ini (section [WidgetFilter]).
        private void SaveFilterSetting(string mode, double freqMHz = 0)
        {
            var values = new Dictionary<string, string> { { "Mode", mode } };

            if (mode.StartsWith("BAND") && freqMHz > 0)
                values["Frequency"] = freqMHz.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
            else if (mode == "LIST" && selectedCustomBands.Count > 0)
                values["Bands"] = string.Join(",", selectedCustomBands);
            else
                values["Bands"] = "";

            ConfigIni.WriteValues("WidgetFilter", values);
        }
        private void FuncButton_MouseWheel(object sender, MouseEventArgs e)
        {
            Control ctrl = sender as Control;
            if (ctrl == null) return;

            string mode = lblMode.Text?.ToUpper().Trim() ?? "";

            // ==================== CW mode ====================
            if (mode == "CW" || mode == "CW-R")
            {
                if (e.Delta > 0)
                    currentWpm = Math.Min(60, currentWpm + 1);
                else
                    currentWpm = Math.Max(10, currentWpm - 1);

                UpdateWinKeyerSpeed(currentWpm);

                // Tooltip
                Point p = ctrl.PointToClient(Cursor.Position);
                wpmToolTip.Show($"{currentWpm} WPM", ctrl, p.X + 15, p.Y + 15, 1200);
                return;
            }

            // ==================== PHONE / VOICE mode ====================
            if (mode == "USB" || mode == "LSB" || mode == "AM" || mode == "FM")
            {
                if (e.Delta > 0)
                    voiceVolume = Math.Min(100, voiceVolume + 5);
                else
                    voiceVolume = Math.Max(0, voiceVolume - 5);

                // Live volume on the sample provider (safe and free of crackles)
                lock (audioLock)
                {
                    if (volumeProvider != null)
                    {
                        volumeProvider.Volume = voiceVolume / 100f;
                    }
                }

                // Tooltip
                Point p = ctrl.PointToClient(Cursor.Position);
                volumeToolTip.Show($"Voice Volume: {voiceVolume}%", ctrl, p.X + 15, p.Y + 15, 1400);
            }
        }



        private void UpdateWinKeyerSpeed(int wpm)
        {
            if (string.IsNullOrEmpty(widgetWinKeyerPort) || widgetWinKeyerPort.Equals("NONE", StringComparison.OrdinalIgnoreCase)) return;

            if (!_wkController.IsConnected || _wkController.PortName != widgetWinKeyerPort)
            {
                _wkController.SetPort(widgetWinKeyerPort);
                _wkController.Open();
            }

            _wkController.SetSpeed(wpm);
        }

        private void ProcessVoiceQueue()
        {
            lock (voiceLock)
            {
                if (isVoiceProcessing) return;
                isVoiceProcessing = true;
            }

            Task.Run(() =>
            {
                try
                {
                    while (voiceQueue.TryDequeue(out string filePath))
                    {
                        if (!File.Exists(filePath)) continue;

                        // Switch PTT on
                        SendPttCommand(true);

                        PlayVoiceFile(filePath);

                        // Wait until the file has finished playing. The timeout keeps the
                        // queue alive even if a device never reports the end of the file.
                        TimeSpan waitTime = lastVoiceDuration > TimeSpan.Zero
                            ? lastVoiceDuration
                            : TimeSpan.FromSeconds(30);

                        playbackFinished.Wait(waitTime + TimeSpan.FromSeconds(5));

                        Thread.Sleep(80); // short pause between the files
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[Voice-Keyer] Queue Fehler: {ex.Message}");
                }
                finally
                {
                    SendPttCommand(false);

                    lock (voiceLock)
                    {
                        isVoiceProcessing = false;
                    }
                }
            });
        }
        private void PlayVoiceFile(string filePath)
        {
            if (!File.Exists(filePath))
            {
                System.Diagnostics.Debug.WriteLine($"[Voice] Datei nicht gefunden: {filePath}");
                LogMessage($"Voice-Keyer: Datei nicht gefunden ({Path.GetFileName(filePath)}).");
                playbackFinished.Set();
                return;
            }

            lock (audioLock)
            {
                lastVoiceDuration = TimeSpan.Zero;

                // The configured device first; if it is gone (device number changed),
                // fall back to the Windows default mapper.
                int[] devices = widgetSoundCardId == -1
                    ? new[] { -1 }
                    : new[] { widgetSoundCardId, -1 };

                var tried = new StringBuilder();

                foreach (int device in devices)
                {
                    string deviceName = device < 0 ? "Windows default" : GetWaveOutDeviceName(device);
                    try
                    {
                        StartPlayback(filePath, device);
                        return;
                    }
                    catch (Exception ex)
                    {
                        tried.AppendLine($"  {deviceName}: {ex.Message}");
                        System.Diagnostics.Debug.WriteLine($"[Voice] Geraet {deviceName} fehlgeschlagen: {ex.Message}");

                        waveOut?.Dispose();
                        waveOut = null;
                    }
                }

                // Make a failing playback visible instead of staying silent
                playbackFinished.Set();

                string message =
                    "Voice-Keyer konnte die Datei nicht abspielen.\r\n\r\n" +
                    "Windows hat kein Ausgabegerät geöffnet:\r\n" + tried + "\r\n" +
                    "Das bedeutet in der Regel, dass die Windows-Audiowiedergabe gerade\r\n" +
                    "nicht arbeitet (Audiodienst oder Audiogerät). Bitte prüfen: läuft der\r\n" +
                    "Windows-Audiodienst, ist ein Lautsprecher als Standardgerät gesetzt und\r\n" +
                    "geben andere Programme Ton aus?";

                LogMessage(message);
                BeginInvoke(new Action(() =>
                    MessageBox.Show(this, message, "DX Statuszeile", MessageBoxButtons.OK, MessageBoxIcon.Warning)));
            }
        }

        private void StartPlayback(string filePath, int deviceNumber)
        {
            waveOut?.Stop();
            waveOut?.Dispose();
            waveOut = null;
            audioReader?.Dispose();

            audioReader = new WaveFileReader(filePath);
            lastVoiceDuration = audioReader.TotalTime;

            volumeProvider = new VolumeSampleProvider(audioReader.ToSampleProvider())
            {
                Volume = voiceVolume / 100f
            };

            // 16 bit PCM output: every waveOut device and the Windows default
            // mapper accept this format without an additional conversion.
            var pcmProvider = new SampleToWaveProvider16(volumeProvider);

            playbackFinished.Reset();

            var player = new WaveOutEvent
            {
                DeviceNumber = deviceNumber // -1 selects the Windows default mapper
            };
            player.PlaybackStopped += (s, e) => playbackFinished.Set();

            waveOut = player;
            player.Init(pcmProvider);
            player.Play();

            LogMessage($"Voice-Keyer: {Path.GetFileName(filePath)} gestartet " +
                       $"(Device {deviceNumber}, {lastVoiceDuration.TotalSeconds:F1} s, {voiceVolume} %).");
        }

        private void DebugSoundDevices()
        {
            uint deviceCount = waveOutGetNumDevs();
            System.Diagnostics.Debug.WriteLine("=== WaveOut devices ===");
            for (int i = 0; i < deviceCount; i++)
            {
                System.Diagnostics.Debug.WriteLine($"[{i}] {GetWaveOutDeviceName(i)}");
            }
            System.Diagnostics.Debug.WriteLine($"Your configured device ID: {widgetSoundCardId}");
        }

        /// <summary>
        /// Reads the product name of a waveOut device straight from winmm.dll,
        /// without any additional NAudio assembly.
        /// </summary>
        private static string GetWaveOutDeviceName(int deviceNumber)
        {
            try
            {
                var caps = new WAVEOUTCAPS();
                if (waveOutGetDevCaps((IntPtr)deviceNumber, ref caps, Marshal.SizeOf(caps)) == 0)
                    return caps.szPname;
            }
            catch { }

            return "(unknown)";
        }

        private void LoadFilterSetting()
        {
            var section = ConfigIni.ReadSection("WidgetFilter");
            if (section.Count == 0) return;

            string mode = "ALL";
            double freqMHz = 0;
            List<string> bands = new List<string>();

            string temp;
            if (section.TryGetValue("Mode", out temp) && !string.IsNullOrEmpty(temp))
                mode = temp;

            if (section.TryGetValue("Frequency", out temp))
                double.TryParse(temp, System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out freqMHz);

            if (section.TryGetValue("Bands", out temp) && !string.IsNullOrEmpty(temp))
                bands = new List<string>(temp.Split(','));

            lastFilterMode = mode;
            selectedCustomBands = bands;

            // Update the display
            if (mode == "LIST")
            {
                if (bands.Count == 0)
                    lblClusterFilter.Text = "Spots\n[Keine]";
                else if (bands.Count <= 2)
                    lblClusterFilter.Text = $"Spots\n{string.Join(",", bands)}";
                else
                    lblClusterFilter.Text = $"Spots\nList ({bands.Count})";
            }
            else
            {
                lblClusterFilter.Text = $"Spots\n{mode}";
            }

            // Send the filter to the main program
            if (mode.StartsWith("BAND"))
            {
                double useFreq = _currentRadioInfo.FrequencyMHz > 0 ? _currentRadioInfo.FrequencyMHz : freqMHz;
                if (useFreq > 0)
                    SendClusterFilterWithFrequency(mode, useFreq);
            }
            else if (mode == "LIST")
            {
                SendClusterFilterToMain("LIST");
            }
            else
            {
                SendClusterFilterToMain(mode);
            }
        }



        private void LoadHardwareSettingsFromSharedIni()
        {
            // config.ini always lives in the program directory (next to the EXE)
            string iniPath = ProgramFile("config.ini");

            if (!File.Exists(iniPath))
            {
                // No more popup: in integrated mode the application also starts without an INI.
                System.Diagnostics.Debug.WriteLine($"config.ini nicht gefunden: {iniPath}");
                return;
            }

            try
            {
                using (FileStream fs = new FileStream(iniPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    using (StreamReader reader = new StreamReader(fs, Encoding.UTF8))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            line = line.Trim();

                            if (string.IsNullOrEmpty(line) || line.StartsWith(";") || line.StartsWith("#"))
                                continue;

                            int equalIndex = line.IndexOf('=');
                            if (equalIndex > 0)
                            {
                                string key = line.Substring(0, equalIndex).Trim();
                                string val = line.Substring(equalIndex + 1).Trim();

                                // We check the key exactly
                                if (string.Equals(key, "WinKeyerPort", StringComparison.OrdinalIgnoreCase))
                                {
                                    widgetWinKeyerPort = val;
                                }
                                else if (string.Equals(key, "SoundCardID", StringComparison.OrdinalIgnoreCase))
                                {
                                    int.TryParse(val, out widgetSoundCardId);
                                }
                                else if (string.Equals(key, "PttMode", StringComparison.OrdinalIgnoreCase))
                                {
                                    string mode = val.ToUpperInvariant();
                                    pttMode = (mode == "COM" || mode == "RIGCTL" || mode == "COMMANDER")
                                        ? mode
                                        : "VOX";
                                }
                                else if (string.Equals(key, "PttPort", StringComparison.OrdinalIgnoreCase))
                                {
                                    pttPort = val;
                                }
                                else if (string.Equals(key, "PttLine", StringComparison.OrdinalIgnoreCase))
                                {
                                    pttLine = string.Equals(val, "DTR", StringComparison.OrdinalIgnoreCase) ? "DTR" : "RTS";
                                }
                                else if (string.Equals(key, "PttInverted", StringComparison.OrdinalIgnoreCase))
                                {
                                    pttInverted = (val == "1");
                                }
                                else if (string.Equals(key, "PttHost", StringComparison.OrdinalIgnoreCase))
                                {
                                    if (!string.IsNullOrWhiteSpace(val)) pttHost = val;
                                }
                                else if (string.Equals(key, "PttRigctlPort", StringComparison.OrdinalIgnoreCase))
                                {
                                    if (int.TryParse(val, out int parsedPttPort) && parsedPttPort > 0 && parsedPttPort <= 65535)
                                    {
                                        pttRigctlPort = parsedPttPort;
                                    }
                                }
                                else if (string.Equals(key, "CatMode", StringComparison.OrdinalIgnoreCase))
                                {
                                    catMode = string.Equals(val, "RIGCTL", StringComparison.OrdinalIgnoreCase)
                                        ? "RIGCTL"
                                        : "AUTO";
                                }
                                else if (string.Equals(key, "CatHost", StringComparison.OrdinalIgnoreCase))
                                {
                                    if (!string.IsNullOrWhiteSpace(val)) catHost = val;
                                }
                                else if (string.Equals(key, "CatRigctlPort", StringComparison.OrdinalIgnoreCase))
                                {
                                    if (int.TryParse(val, out int parsedCatPort) && parsedCatPort > 0 && parsedCatPort <= 65535)
                                    {
                                        catRigctlPort = parsedCatPort;
                                    }
                                }
                                // ====== NEW: read the SpotCollector settings ======
                                else if (string.Equals(key, "SpotCollectorEnabled", StringComparison.OrdinalIgnoreCase))
                                {
                                    spotCollectorEnabled = (val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase));
                                }
                                else if (string.Equals(key, "SpotCollectorHost", StringComparison.OrdinalIgnoreCase))
                                {
                                    spotCollectorHost = val;
                                }
                                else if (string.Equals(key, "SpotCollectorPort", StringComparison.OrdinalIgnoreCase))
                                {
                                    int.TryParse(val, out spotCollectorPort);
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Fehler beim Lesen: " + ex.Message);
            }
        }


        private void SendClusterFilterToMain(string mode)
        {
            string payload = mode;

            if ((mode == "BAND" || mode == "BAND±1" || mode == "BAND±2") && _currentRadioInfo.FrequencyMHz > 0)
            {
                payload += "|" + _currentRadioInfo.FrequencyMHz.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
            }
            else if (mode == "LIST" && selectedCustomBands.Count > 0)
            {
                payload += "|" + string.Join(",", selectedCustomBands);
            }

            SendFilterToHost(payload);
        }

        // Reports the filter directly to the main window (same process).
        private void SendFilterToHost(string payload)
        {
            if (string.IsNullOrEmpty(payload)) return;

            if (SpotFilterChanged != null)
                SpotFilterChanged(payload);

            LogMessage($"Filter gesendet: {payload}");
        }





        // Helper method: tries a short TCP connection to the SC web server
        private async Task<bool> CheckSpotCollectorWebServer(string host, int port)
        {
            using (HttpClient client = new HttpClient())
            {
                // For testing we raise the timeout to 2 seconds
                client.Timeout = TimeSpan.FromMilliseconds(2000);

                try
                {
                    string baseUrl = host.Trim().ToLower();

                    // IPv6/localhost clean-up: if "localhost" causes trouble,
                    // we force IPv4 because many amateur radio tools only listen there
                    if (baseUrl == "localhost")
                    {
                        baseUrl = "127.0.0.1";
                    }

                    if (!baseUrl.StartsWith("http://") && !baseUrl.StartsWith("https://"))
                    {
                        baseUrl = "http://" + baseUrl;
                    }

                    // Make sure baseUrl does not end with a slash
                    baseUrl = baseUrl.TrimEnd('/');

                    string fullUrl = $"{baseUrl}:{port}/spots";

                    // IMPORTANT: this writes the URL to the Visual Studio output window
                    System.Diagnostics.Debug.WriteLine($"[SC-Check] Rufe auf: {fullUrl}");

                    using (HttpResponseMessage response = await client.GetAsync(fullUrl))
                    {
                        System.Diagnostics.Debug.WriteLine($"[SC-Check] Status erhalten: {response.StatusCode}");
                        return response.IsSuccessStatusCode || ((int)response.StatusCode >= 300 && (int)response.StatusCode < 500);
                    }
                }
                catch (Exception ex)
                {
                    // Gives us the hard reason (e.g. TaskCanceledException on timeout)
                    System.Diagnostics.Debug.WriteLine($"[SC-Check KRITISCH]: {ex.GetBaseException().Message}");
                    return false;
                }
            }
        }



        // ==================== Tune ====================
        private void BtnTune_Click(object sender, EventArgs e)
        {
            if (!tuneActive) StartTune();
            else StopTune();
        }
        private void AnchorTimer_Tick(object sender, EventArgs e)
        {
            // The main window now positions the widget itself (same process).
        }

        private void ShowBandSelectionDialog()
        {
            Form dialog = new Form
            {
                Text = "Bänder für Spot-Filter auswählen",
                FormBorderStyle = FormBorderStyle.FixedToolWindow,
                StartPosition = FormStartPosition.Manual,
                Width = 200,
                Height = 380,
                BackColor = Color.FromArgb(30, 30, 30),
                ForeColor = Color.White,
                ShowInTaskbar = false,
                TopMost = true
            };

            // Position it directly above / below the label
            Point screenLoc = lblClusterFilter.PointToScreen(Point.Empty);
            dialog.Left = screenLoc.X;
            dialog.Top = screenLoc.Y - dialog.Height - 5;

            if (dialog.Top < 0)
                dialog.Top = screenLoc.Y + lblClusterFilter.Height + 5;

            CheckedListBox clbBands = new CheckedListBox
            {
                Left = 12,
                Top = 12,
                Width = 170,
                Height = 280,
                BackColor = Color.FromArgb(45, 45, 45),
                ForeColor = Color.White,
                Font = new Font("Consolas", 11F, FontStyle.Bold),
                CheckOnClick = true
            };

            string[] allBands = { "160m", "80m", "60m", "40m", "30m", "20m", "17m", "15m", "12m", "10m", "6m", "4m" };
            clbBands.Items.AddRange(allBands);

            // Restore the previous selection
            for (int i = 0; i < clbBands.Items.Count; i++)
            {
                if (selectedCustomBands.Contains(clbBands.Items[i].ToString()))
                    clbBands.SetItemChecked(i, true);
            }

            Button btnOk = new Button
            {
                Text = "OK",
                Left = 12,
                Top = 305,
                Width = 170,
                Height = 35,
                BackColor = Color.FromArgb(70, 70, 70),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };

            btnOk.Click += (s, args) =>
            {
                selectedCustomBands.Clear();
                foreach (var item in clbBands.CheckedItems)
                {
                    selectedCustomBands.Add(item.ToString());
                }

                // Update the label
                if (selectedCustomBands.Count == 0)
                    lblClusterFilter.Text = "Spots\n[Keine]";
                else if (selectedCustomBands.Count <= 2)
                    lblClusterFilter.Text = $"Spots\n{string.Join(",", selectedCustomBands)}";
                else
                    lblClusterFilter.Text = $"Spots\nList ({selectedCustomBands.Count})";

                // IMPORTANT: only now send the filter to the main program


                LogMessage($"LIST-Filter gesendet mit {selectedCustomBands.Count} Bändern: {string.Join(",", selectedCustomBands)}");

                dialog.Close();
                lastFilterMode = "LIST";     // NEW
                SaveFilterSetting("LIST");
                SendClusterFilterToMain("LIST");
            };

            Button btnCancel = new Button
            {
                Text = "Abbrechen",
                Left = 12,
                Top = 345,
                Width = 170,
                Height = 30,
                BackColor = Color.FromArgb(70, 70, 70),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnCancel.Click += (s, args) => dialog.Close();

            dialog.Controls.Add(clbBands);
            dialog.Controls.Add(btnOk);
            dialog.Controls.Add(btnCancel);

            dialog.ShowDialog();
        }
        private void StartTune()
        {
            savedFreqMHz = _currentRadioInfo.FrequencyMHz;
            savedMode = _currentRadioInfo.Mode;
            _controller.StartTune(_currentRadioInfo.FrequencyMHz, _currentRadioInfo.Mode);

            tuneActive = true;
            UpdateTxRxDisplay(true);
            btnTune.BackColor = Color.Red;
            tuneTimer.Start();
            LogMessage("Tune gestartet");
        }

        private void StopTune()
        {
            tuneTimer.Stop();
            _controller.StopTune(savedFreqMHz, savedMode);

            tuneActive = false;
            UpdateTxRxDisplay(false);
            btnTune.BackColor = Color.LightGreen;
            LogMessage("Tune beendet");
        }

        private void TuneTimer_Tick(object sender, EventArgs e) => StopTune();

        // ==================== Frequency and mode ====================
        private void SendFrequencyToCommander()
        {
            if (TryGetFrequency(out double freqMHz))
                _controller.SetFrequency(freqMHz);
        }

        private void SendFrequencyToN1MM(double freqMHz)
        {
            _controller.SetFrequencyN1MM(freqMHz);
        }

        private void BtnSendCmd_Click(object sender, EventArgs e)
        {
            if (!TryGetFrequency(out double freqMHz))
            {
                LogMessage("Ungültige Frequenz");
                return;
            }
            SendFrequencyToCommander();
        }

        private void BtnSendN1MM_Click(object sender, EventArgs e)
        {
            if (!TryGetFrequency(out double freqMHz))
            {
                LogMessage("Ungültige Frequenz");
                return;
            }
            SendFrequencyToN1MM(freqMHz);
        }

        private bool TryGetFrequency(out double freqMHz)
        {
            return double.TryParse(txtFrequency.Text.Replace(',', '.'),
                System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture,
                out freqMHz);
        }

        private void SendFrequencyToActiveApp(double newFreqMHz)
        {
            string app = _currentRadioInfo.App.ToUpper();
            if (app.Contains("DXLAB") || app.Contains("COMMANDER"))
                _controller.SetFrequency(newFreqMHz);
            else if (app.Contains("N1MM"))
                _controller.SetFrequencyN1MM(newFreqMHz);
            else if (app.Contains("RIGCTL"))
                _rigctlController.SetFrequency(newFreqMHz);
        }

        private void SendModeToActiveApp(string newMode)
        {
            string app = _currentRadioInfo.App.ToUpper();
            if (app.Contains("DXLAB") || app.Contains("COMMANDER"))
                _controller.SetMode(newMode);
            else if (app.Contains("N1MM"))
                _controller.SetModeN1MM(newMode);
            else if (app.Contains("RIGCTL"))
                _rigctlController.SetMode(newMode);
        }

        private void ModeMenuItem_Click(object sender, EventArgs e)
        {
            if (sender is ToolStripMenuItem item)
            {
                string selectedMode = item.Text;
                if (hasActiveConnection && selectedMode != _currentRadioInfo.Mode)
                {
                    SendModeToActiveApp(selectedMode);
                }
            }
        }

        // ==================== Band change ====================
        private void BtnBandUp_Click(object sender, EventArgs e) => ChangeBand(1);
        private void BtnBandDown_Click(object sender, EventArgs e) => ChangeBand(-1);
        private void ChangeBand(int direction)
        {
            if (!hasActiveConnection || _currentRadioInfo == null) return;

            double currentMHz = _currentRadioInfo.FrequencyMHz;
            double newFreqMHz = GetNextBandFrequency(currentMHz, direction);

            if (Math.Abs(newFreqMHz - currentMHz) < 0.001)
            {
                LogMessage("Bandwechsel: Ende der Bandliste erreicht");
                return;
            }

            LogMessage($"Bandwechsel: {currentMHz:F5} MHz → {newFreqMHz:F5} MHz");

            // 1. Send the new frequency to the radio
            SendFrequencyToActiveApp(newFreqMHz);

            // 2. Immediately send the filter with the NEW frequency (if it depends on the band)
            if (lastFilterMode == "BAND" || lastFilterMode == "BAND±1" || lastFilterMode == "BAND±2")
            {
                SendClusterFilterWithNewFrequency(lastFilterMode, newFreqMHz);
                LogMessage($"Filter sofort nachgesendet mit neuer Frequenz: {lastFilterMode} @ {newFreqMHz:F3} MHz");

                // 3. NEW: save the filter setting
                SaveFilterSetting(lastFilterMode, newFreqMHz);
            }
        }

        private void SendClusterFilterWithNewFrequency(string mode, double newFreqMHz)
        {
            string payload = mode + "|" + newFreqMHz.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
            SendFilterToHost(payload);
        }
        private void SendClusterFilterWithFrequency(string mode, double freqMHz)
        {
            string payload = mode + "|" + freqMHz.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
            SendFilterToHost(payload);
        }
        private double GetNextBandFrequency(double currentMHz, int direction)
        {
            double[] bandEdges = { 1.8, 3.5, 5.0, 7.0, 10.1, 14.0, 18.068, 21.0, 24.89, 28.0, 50.0, 70.0 };
            int currentIndex = -1;

            for (int i = 0; i < bandEdges.Length; i++)
            {
                if (currentMHz >= bandEdges[i] && currentMHz < GetBandUpperEdge(bandEdges[i]))
                {
                    currentIndex = i;
                    break;
                }
            }

            if (currentIndex == -1)
            {
                for (int i = 0; i < bandEdges.Length; i++)
                {
                    if (bandEdges[i] > currentMHz)
                    {
                        currentIndex = i - 1;
                        break;
                    }
                }
                if (currentIndex == -1) currentIndex = bandEdges.Length - 1;
            }

            if (direction > 0 && currentIndex == bandEdges.Length - 1) return currentMHz;
            if (direction < 0 && currentIndex == 0) return currentMHz;

            int newIndex = currentIndex + direction;
            double oldBandStart = bandEdges[currentIndex];
            double newBandStart = bandEdges[newIndex];
            double offset = currentMHz - oldBandStart;
            double newFreq = newBandStart + offset;
            double bandUpper = GetBandUpperEdge(newBandStart);

            if (newFreq >= bandUpper) newFreq = bandUpper - 0.05;
            if (newFreq < newBandStart) newFreq = newBandStart;

            return newFreq;
        }

        private double GetBandUpperEdge(double bandStart)
        {
            if (bandStart == 1.8) return 2.0;
            if (bandStart == 3.5) return 4.0;
            if (bandStart == 5.0) return 5.45;
            if (bandStart == 7.0) return 7.3;
            if (bandStart == 10.1) return 10.15;
            if (bandStart == 14.0) return 14.35;
            if (bandStart == 18.068) return 18.168;
            if (bandStart == 21.0) return 21.45;
            if (bandStart == 24.89) return 24.99;
            if (bandStart == 28.0) return 29.7;
            if (bandStart == 50.0) return 54.0;
            if (bandStart == 70.0) return 71.0;
            return bandStart + 0.5;
        }

        // ==================== UI Events ====================
        private void LblFreq_MouseWheel(object sender, MouseEventArgs e)
        {
            if (!hasActiveConnection || _currentRadioInfo == null) return;

            int clicks = e.Delta / 120;
            double frequencyChangeMHz = clicks * 0.001;
            double newFreqMHz = _currentRadioInfo.FrequencyMHz + frequencyChangeMHz;

            if (newFreqMHz < 0.1) return;

            LogMessage($"Fein-Tuning: {(clicks > 0 ? "+" : "")}{clicks} kHz → {newFreqMHz:F5} MHz");
            SendFrequencyToActiveApp(newFreqMHz);
        }

        private void LblTxRx_MouseDown(object sender, MouseEventArgs e)
        {
            if (lblTxRx.Text == "RX" && e.Button == MouseButtons.Right)
            {
                if (!tuneActive) StartTune();
            }
            else if (lblTxRx.Text == "TX" && e.Button == MouseButtons.Left)
            {
                if (tuneActive) StopTune();
            }
        }

        private void UpdateTxRxDisplay(bool tx)
        {
            if (tx)
            {
                lblTxRx.Text = "TX";
                lblTxRx.BackColor = Color.DarkRed;
                lblTxRx.ForeColor = Color.White;
            }
            else
            {
                lblTxRx.Text = "RX";
                lblTxRx.BackColor = Color.DarkGreen;
                lblTxRx.ForeColor = Color.White;
            }
        }

        private void TxtFrequency_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                SendFrequencyToCommander();
            }
        }

        private void RequestCommanderStatus()
        {
            string freq = _controller.GetCurrentFrequencyRaw();
            string mode = _controller.GetCurrentModeRaw();
            LogMessage($"Statusabfrage → Freq: {freq} | Mode: {mode}");
        }

        // ==================== Form controls and borderless design ====================
        private void SetupFormControls()
        {
            // Remove the border and set a fixed initial size (overridden by the timer)
            this.FormBorderStyle = FormBorderStyle.None;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Text = "DX Statuszeile";
            this.ShowInTaskbar = false;
            this.Width = 800;
            this.Height = 80;

            // Keep invisible controls in the background
            txtLog = new TextBox { Multiline = true, ReadOnly = true };
            txtFrequency = new TextBox { Text = "14.074" };
            txtFrequency.KeyDown += TxtFrequency_KeyDown;
            btnSendCmd = new Button(); btnSendCmd.Click += BtnSendCmd_Click;
            btnSendN1MM = new Button(); btnSendN1MM.Click += BtnSendN1MM_Click;
            btnTune = new Button { BackColor = Color.LightGreen }; btnTune.Click += BtnTune_Click;

            // Initialise the status panel
            pnlStatus = new TransparentPanel
            {
                Dock = DockStyle.Fill,
                Height = 80,
                BackColor = Color.Black
            };

            // ==================== LEFT HALF (compact) ====================
            lblFreq = new Label
            {
                Left = 10,
                Top = 12,
                Height = 55,
                ForeColor = Color.Lime,
                Font = new Font("Consolas", 20, FontStyle.Bold), // slightly smaller for a better fit
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "0.00000 MHz",
                Cursor = Cursors.Hand
            };
            lblFreq.MouseWheel += LblFreq_MouseWheel;

            btnBandDown = new Button
            {
                Text = "↓",
                Top = 20,
                Width = 32,
                Height = 38,
                Font = new Font("Consolas", 14, FontStyle.Bold),
                BackColor = Color.FromArgb(70, 70, 70),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnBandDown.Click += BtnBandDown_Click;

            btnBandUp = new Button
            {
                Text = "↑",
                Top = 20,
                Width = 32,
                Height = 38,
                Font = new Font("Consolas", 14, FontStyle.Bold),
                BackColor = Color.FromArgb(70, 70, 70),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnBandUp.Click += BtnBandUp_Click;

            lblMode = new Label
            {
                Top = 17,
                Width = 90, // more compact
                Height = 45,
                ForeColor = Color.Yellow,
                Font = new Font("Consolas", 14, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "---"
            };

            lblTxRx = new Label
            {
                Top = 13,
                Width = 65, // more compact
                Height = 55,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Consolas", 18, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.DarkGreen,
                Text = "RX",
                Cursor = Cursors.Hand
            };
            lblTxRx.MouseDown += LblTxRx_MouseDown;

            lblSource = new Label
            {
                Top = 13,
                Width = 90, // more compact
                Height = 55,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Consolas", 14, FontStyle.Bold),
                ForeColor = Color.Lime,
                BackColor = Color.FromArgb(20, 20, 20),
                Text = string.Empty
            };

            // Mode context menu
            menuModeSelection = new ContextMenuStrip();
            string[] modes = { "LSB", "USB", "CW", "CW-R", "DATA-L", "DATA-U", "RTTY", "RTTY-R", "FM", "AM" };
            foreach (string m in modes)
            {
                ToolStripMenuItem item = new ToolStripMenuItem(m);
                item.Click += ModeMenuItem_Click;
                menuModeSelection.Items.Add(item);
            }

            // ==================== RIGHT HALF (new: DX cluster filter) ====================
            lblClusterFilter = new Label
            {
                Top = 13,
                Width = 140,
                Height = 55,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Consolas", 14, FontStyle.Bold),
                ForeColor = Color.Orange,
                BackColor = Color.FromArgb(25, 25, 25),

                Text = "Spots\nAll", // initial value is two lines
                Cursor = Cursors.Hand
            };
            lblClusterFilter.Click += LblClusterFilter_Click; // opens the menu on left click

            // Create the cluster context menu
            menuClusterSelection = new ContextMenuStrip();
            string[] clusterOptions = { "NONE", "ALL", "BAND", "BAND±1", "BAND±2", "LIST" };
            foreach (string opt in clusterOptions)
            {
                ToolStripMenuItem item = new ToolStripMenuItem(opt);
                item.Click += ClusterMenuItem_Click;
                menuClusterSelection.Items.Add(item);
            }

            // Create the 6 function keys
            for (int i = 0; i < 6; i++)
            {
                btnFuncKeys[i] = new Button
                {
                    BackColor = Color.FromArgb(50, 50, 50),
                    ForeColor = Color.White,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Consolas", 10, FontStyle.Bold),
                    Tag = i // stores the index (0-5) in the button
                };
                btnFuncKeys[i].FlatAppearance.BorderColor = Color.Gray;

                // Events for left and right click
                btnFuncKeys[i].MouseDown += FuncKey_MouseDown;

                pnlStatus.Controls.Add(btnFuncKeys[i]);
            }
            // Add the controls to the panel
            pnlStatus.Controls.Add(lblFreq);
            pnlStatus.Controls.Add(btnBandDown);
            pnlStatus.Controls.Add(btnBandUp);
            pnlStatus.Controls.Add(lblMode);
            pnlStatus.Controls.Add(lblTxRx);
            pnlStatus.Controls.Add(lblSource);
            pnlStatus.Controls.Add(lblClusterFilter); // new

            this.Controls.Add(pnlStatus);
            
        }

        // ==================== Window messages ====================
        // Data exchange with the main window now uses methods and events;
        // WM_COPYDATA is no longer needed.
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
        }

        // Draws a thin border around the widget
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            ControlPaint.DrawBorder(e.Graphics, this.ClientRectangle,
                Color.FromArgb(80, 80, 80), 2, ButtonBorderStyle.Solid,
                Color.FromArgb(80, 80, 80), 2, ButtonBorderStyle.Solid,
                Color.FromArgb(80, 80, 80), 2, ButtonBorderStyle.Solid,
                Color.FromArgb(80, 80, 80), 2, ButtonBorderStyle.Solid);
        }

        // ==================== UDP & Parsing ====================
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            StartUdpListener();
            RequestCommanderStatus();
            StartCatPolling();
        }

        private void StartUdpListener()
        {
            try
            {
                IPEndPoint localEP = new IPEndPoint(IPAddress.Parse("127.0.0.1"), UdpListenPort);
                udpListener = new UdpClient();
                udpListener.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udpListener.Client.Bind(localEP);

                isListening = true;
                listenThread = new Thread(ListenForPackets) { IsBackground = true };
                listenThread.Start();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Fehler beim Starten des Listeners: {ex.Message}");
            }
        }

        private void ListenForPackets()
        {
            IPEndPoint remoteEP = new IPEndPoint(IPAddress.Any, 0);
            while (isListening)
            {
                try
                {
                    byte[] bytes = udpListener.Receive(ref remoteEP);
                    string rawData = Encoding.UTF8.GetString(bytes);

                    this.BeginInvoke(new Action(() =>
                    {
                        ParseAndLogRadioInfo(rawData);
                    }));
                }
                catch { }
            }
        }

        private void ParseAndLogRadioInfo(string xmlData)
        {
            // In rigctl mode the poller owns the radio state. Stray UDP packets
            // from Commander or N1MM+ must not overwrite the displayed values.
            if (IsCatRigctl) return;

            lastUdpPacketReceived = DateTime.Now;

            RadioInfo newInfo = RadioInfo.Parse(xmlData);

            if (newInfo.FrequencyMHz > 0.1)
            {
                bool wasDisconnected = !hasActiveConnection;

                hasActiveConnection = true;
                _currentRadioInfo = newInfo;


                if (wasDisconnected)
                {
                    System.Diagnostics.Debug.WriteLine("[Parser] → Restore wird direkt aufgerufen");
                    RestorePreviousFilterAfterReconnect();
                }

                UpdateRigDisplay(_currentRadioInfo.FrequencyMHz, _currentRadioInfo.Mode);
            }
        }

        // ==================== CAT control through rigctl ====================

        /// <summary>
        /// Starts the background poller that reads frequency and mode from the
        /// rigctl server. It only runs when rigctl is the configured CAT source.
        /// </summary>
        private void StartCatPolling()
        {
            if (!IsCatRigctl || catPolling) return;

            catPolling = true;
            catPollThread = new Thread(CatPollLoop) { IsBackground = true, Name = "rigctl-cat" };
            catPollThread.Start();
            LogMessage($"CAT-Steuerung über rigctl: {catHost}:{catRigctlPort}");
        }

        private void StopCatPolling()
        {
            catPolling = false;
        }

        /// <summary>
        /// Polls the radio in the background so that a slow or unreachable server
        /// can never block the user interface.
        /// </summary>
        private void CatPollLoop()
        {
            while (catPolling && !IsDisposed)
            {
                double frequencyMHz;
                string mode;
                bool reachable = _rigctlController.TryReadState(out frequencyMHz, out mode);

                try
                {
                    if (IsDisposed || !catPolling) return;
                    if (!IsHandleCreated)
                    {
                        Thread.Sleep(200);
                        continue;
                    }
                    BeginInvoke(new Action(() => ApplyCatState(reachable, frequencyMHz, mode)));
                }
                catch (InvalidOperationException)
                {
                    // The window is closing; the next pass leaves the loop
                    Thread.Sleep(200);
                    continue;
                }
                catch
                {
                    return;
                }

                // Slower polling while the server is down keeps the log quiet
                Thread.Sleep(reachable ? 2000 : 4000);
            }
        }

        /// <summary>
        /// Applies the state read by the poller. The display and the filter behave
        /// exactly as if N1MM+ or DXLab had reported the same data.
        /// </summary>
        private void ApplyCatState(bool reachable, double frequencyMHz, string mode)
        {
            if (IsDisposed || !IsCatRigctl) return;

            if (!reachable)
            {
                if (hasActiveConnection)
                {
                    hasActiveConnection = false;
                    UpdateRigDisplay(0, "---");
                    SetClusterFilterToAllWhenNoConnection();
                    LogMessage("rigctl: Verbindung verloren");
                }
                return;
            }

            bool wasDisconnected = !hasActiveConnection;

            hasActiveConnection = true;
            _currentRadioInfo = new RadioInfo
            {
                App = "RIGCTL",
                FrequencyMHz = frequencyMHz,
                FrequencyHz = (long)Math.Round(frequencyMHz * 1000000.0),
                Mode = string.IsNullOrWhiteSpace(mode) ? "---" : mode,
                RadioNr = "1",
                LastUpdate = DateTime.Now
            };

            if (wasDisconnected)
            {
                RestorePreviousFilterAfterReconnect();
                LogMessage($"rigctl: verbunden mit {catHost}:{catRigctlPort}");
            }

            UpdateRigDisplay(frequencyMHz, _currentRadioInfo.Mode);
        }

        private void LblClusterFilter_Click(object sender, EventArgs e)
        {
            // Shows the selection menu directly below the label
            menuClusterSelection.Show(lblClusterFilter, new Point(0, lblClusterFilter.Height));
        }

        private void ClusterMenuItem_Click(object sender, EventArgs e)
        {
            if (sender is ToolStripMenuItem item)
            {
                string selected = item.Text;

                if (selected == "LIST")
                {
                    ShowBandSelectionDialog();
                    // Saving happens in the dialog after the selection
                }
                else
                {
                    lastFilterMode = selected;
                    lblClusterFilter.Text = $"Spots\n{selected}";

                    // Store the frequency for the band filter only
                    if (selected.StartsWith("BAND"))
                        SaveFilterSetting(selected, _currentRadioInfo.FrequencyMHz);
                    else
                        SaveFilterSetting(selected);

                    // Send it to the main program
                    if (selected.StartsWith("BAND"))
                        SendClusterFilterWithFrequency(selected, _currentRadioInfo.FrequencyMHz);
                    else
                        SendClusterFilterToMain(selected);

                    LogMessage($"Cluster-Filter gesetzt auf: {selected}");
                }
            }
        }





        // Helper method for the clean alignment of the right side (used in both connection states)
        private void PositionRightSideControls(double S)
        {
            int leftHalfWidth = this.Width / 2;
            int gap = (int)(4 * S);

            // 1. Position the cluster element
            lblClusterFilter.Left = leftHalfWidth + gap;
            lblClusterFilter.Width = (int)(90 * S);
            lblClusterFilter.TextAlign = ContentAlignment.MiddleCenter;

            // 2. Determine the active mode to pick the correct array
            string m = lblMode.Text.ToUpper();
            bool isCwMode = (m == "CW" || m == "CW-R");

            // Pick the correct configuration array
            FunctionKeyConfig[] activeConfigs = isCwMode ? cwKeyConfigs : phoneKeyConfigs;

            // 3. Compute the function key grid
            int keysStartX = lblClusterFilter.Left + lblClusterFilter.Width + (int)(10 * S);
            int availableKeysWidth = this.Width - keysStartX - (int)(6 * S);

            int colWidth = (availableKeysWidth - (2 * (int)(4 * S))) / 3;
            int rowHeight = (pnlStatus.Height - (int)(12 * S) - (2 * (int)(4 * S))) / 2;

            for (int i = 0; i < 6; i++)
            {
                if (btnFuncKeys[i] == null) continue;

                int row = i / 3;
                int col = i % 3;

                // Remove borders and margins that could squeeze the text
                btnFuncKeys[i].Margin = new Padding(0);
                btnFuncKeys[i].Padding = new Padding(0);
                btnFuncKeys[i].TextAlign = ContentAlignment.MiddleCenter;

                // Assign the positions
                btnFuncKeys[i].Left = keysStartX + col * (colWidth + (int)(4 * S));
                btnFuncKeys[i].Top = (int)(8 * S) + row * (rowHeight + (int)(4 * S));
                btnFuncKeys[i].Width = colWidth;
                btnFuncKeys[i].Height = rowHeight;

                // Get the text from the profile
                if (activeConfigs[i] != null)
                {
                    btnFuncKeys[i].Text = activeConfigs[i].Caption;
                }
                else
                {
                    btnFuncKeys[i].Text = $"F{i + 1}";
                }

                // ====================== BUTTON TEXT FIX ======================
                float keyFontSize = (float)(rowHeight * 0.39f);     // clearly more conservative

                if (keyFontSize > 10.5f) keyFontSize = 10.5f;
                if (keyFontSize < 7.0f) keyFontSize = 7.0f;

                btnFuncKeys[i].Margin = new Padding(0);
                btnFuncKeys[i].Padding = new Padding(0, 0, 0, 0);   // only a slight top margin
                btnFuncKeys[i].TextAlign = ContentAlignment.MiddleCenter;

                // IMPORTANT: font with an explicit line height
                btnFuncKeys[i].Font = new Font("Consolas", keyFontSize, FontStyle.Bold);

                

                if (Math.Abs(btnFuncKeys[i].Font.Size - keyFontSize) > 0.1f)
                {
                    btnFuncKeys[i].Font = new Font("Consolas", keyFontSize, FontStyle.Bold);
                }
            }
        }
        private void UpdateRigDisplay(double freqMHz, string mode)
        {
            // ==================== ALWAYS SHOW AND SCALE THE RIGHT HALF ====================
            // ==================== MODE ANALYSIS FOR THE FUNCTION KEYS ====================
            string m = mode.ToUpper();
            bool showKeys = true;
            bool isCwMode = (m == "CW" || m == "CW-R");
            bool isPhoneMode = (m == "USB" || m == "LSB" || m == "AM" || m == "FM");


            if (btnFuncKeys == null || pnlStatus == null)
                return;   // not fully initialised yet

            if (m.Contains("RTTY") || m.Contains("DATA") || m.Contains("DIGI"))
            {
                showKeys = false; // hide completely for RTTY and data
            }

            // The cluster filter always stays visible
            lblClusterFilter.Visible = true;

            // Control the visibility of the keys and assign the text matching the active mode
            for (int i = 0; i < 6; i++)
            {
                if (btnFuncKeys[i] != null)
                {
                    btnFuncKeys[i].Visible = showKeys;
                    if (showKeys)
                    {
                        // Assign the text from the correct profile to the GUI

                        // New safe version:
                        if (btnFuncKeys[i] != null)
                        {
                            FunctionKeyConfig[] activeConfigs = isCwMode ? cwKeyConfigs : phoneKeyConfigs;

                            if (activeConfigs[i] != null)
                            {
                                btnFuncKeys[i].Text = string.IsNullOrEmpty(activeConfigs[i].Caption)
                                    ? $"F{i + 1}"
                                    : activeConfigs[i].Caption;
                            }
                            else
                            {
                                btnFuncKeys[i].Text = $"F{i + 1}";
                            }
                        }
                    }
                }
            }

            // Compute the scaling factor (S)
            double baseLeftWidth = 400.0;
            double currentLeftWidth = this.Width / 2.0;
            double S = currentLeftWidth / baseLeftWidth;

            // Adjust the base font size of the right side in advance
            float sizeBase = (float)(11.0 * S);
            if (Math.Abs(lblClusterFilter.Font.Size - sizeBase) > 0.1f)
            {
                lblClusterFilter.Font = new Font("Consolas", sizeBase, FontStyle.Bold);
            }
            // Safety check
            if (lblFreq == null) return;

            // ==================== CONNECTION CHECK (LEFT SIDE ONLY) ====================
            if (!hasActiveConnection)
            {
                // Hide the left controls
                lblMode.Visible = false;
                lblTxRx.Visible = false;
                btnBandDown.Visible = false;
                btnBandUp.Visible = false;

                // lblSource stays visible
                lblSource.Visible = true;

                // Keep "No Connection" narrow so lblSource has room
                lblFreq.Visible = true;
                lblFreq.Text = "No Connection";
                lblFreq.ForeColor = Color.Red;
                lblFreq.TextAlign = ContentAlignment.MiddleLeft;

                float sizeWarn = (float)(14.0 * S);
                if (Math.Abs(lblFreq.Font.Size - sizeWarn) > 0.1f)
                    lblFreq.Font = new Font("Consolas", sizeWarn, FontStyle.Bold);

                // Dynamic width for "No Connection" (about 40 % of the left half)
                int leftHalf = this.Width / 2;
                lblFreq.Left = (int)(12 * S);
                lblFreq.Width = (int)(leftHalf * 0.42);   // important: not too wide

                // Make sure lblSource is positioned correctly
                lblSource.Left = leftHalf - lblSource.Width - (int)(12 * S);
                lblSource.Top = lblClusterFilter.Top;
                lblSource.Height = lblClusterFilter.Height;

                // Position the right side
                PositionRightSideControls(S);

                lblSource.Invalidate();   // force a redraw
                return;
            }

            // ==================== NORMAL OPERATION (CONNECTED) ====================
            // Make all left elements visible again
            lblFreq.Visible = true;
            lblMode.Visible = true;
            lblSource.Visible = true;
            lblTxRx.Visible = true;
            btnBandDown.Visible = true;
            btnBandUp.Visible = true;

            // Format the frequency
            long freqHz = (long)Math.Round(freqMHz * 1000000.0);
            long mhz = freqHz / 1000000;
            long khz = (freqHz % 1000000) / 1000;
            long hz = (freqHz % 1000) / 10;
            lblFreq.Text = $"{mhz}.{khz:D3}.{hz:D2} MHz";
            lblFreq.ForeColor = Color.Lime;
            lblFreq.TextAlign = ContentAlignment.MiddleLeft;

            lblMode.Text = mode;

            // ====== FORCE A REFRESH OF THE CUSTOM-DRAWN LABEL ======
            // Setting the text itself is not needed here because GDI+ now colours it
            // individually in the paint event based on the current connection state.
            lblSource.Invalidate();

            // Compute the font sizes for the left side continuously
            float sizeFreq = (float)(15.0 * S);
            float sizeTxRx = (float)(13.0 * S);

            if (Math.Abs(lblFreq.Font.Size - sizeFreq) > 0.1f) lblFreq.Font = new Font("Consolas", sizeFreq, FontStyle.Bold);
            if (Math.Abs(lblMode.Font.Size - sizeBase) > 0.1f) lblMode.Font = new Font("Consolas", sizeBase, FontStyle.Bold);
            if (Math.Abs(lblSource.Font.Size - sizeBase) > 0.1f) lblSource.Font = new Font("Consolas", sizeBase, FontStyle.Bold);
            if (Math.Abs(lblTxRx.Font.Size - sizeTxRx) > 0.1f) lblTxRx.Font = new Font("Consolas", sizeTxRx, FontStyle.Bold);

            // Set the widths of the left elements
            lblFreq.Width = TextRenderer.MeasureText(lblFreq.Text, lblFreq.Font).Width + 2;
            btnBandDown.Width = (int)(24 * S);
            btnBandUp.Width = (int)(24 * S);
            lblMode.Width = (int)(65 * S);
            lblTxRx.Width = (int)(50 * S);

            // Keep the width stable (about 80-85 * S is enough for DXLAB)
            lblSource.Width = (int)(85 * S);

            lblMode.TextAlign = ContentAlignment.MiddleCenter;

            // ====== EXACT VERTICAL ALIGNMENT WITH THE RIGHT SIDE ======
            lblSource.Top = lblClusterFilter.Top;
            lblSource.Height = lblClusterFilter.Height;

            btnBandDown.Height = (int)(32 * S);
            btnBandUp.Height = (int)(32 * S);
            btnBandDown.Top = 24;
            btnBandUp.Top = 24;

            // Cascading positioning of the left side
            int gap = (int)(4 * S);
            lblFreq.Left = gap;
            btnBandDown.Left = lblFreq.Left + lblFreq.Width + gap;
            btnBandUp.Left = btnBandDown.Left + btnBandDown.Width + (int)(2 * S);

            int leftHalfWidth = this.Width / 2;
            lblSource.Left = leftHalfWidth - lblSource.Width - gap;
            lblTxRx.Left = lblSource.Left - lblTxRx.Width - (int)(8 * S);

            int rightEdgeOfUpButton = btnBandUp.Left + btnBandUp.Width;
            int leftEdgeOfTxRx = lblTxRx.Left;
            int availableSpaceBetween = leftEdgeOfTxRx - rightEdgeOfUpButton;

            lblMode.Left = rightEdgeOfUpButton + (availableSpaceBetween / 2) - (lblMode.Width / 2);

            // Collision protection on the left
            if (lblMode.Left < rightEdgeOfUpButton + 2) lblMode.Left = rightEdgeOfUpButton + 2;
            if (lblMode.Left + lblMode.Width > lblTxRx.Left - 2)
            {
                lblTxRx.Left = lblMode.Left + lblMode.Width + 2;
                lblSource.Left = lblTxRx.Left + lblTxRx.Width + 2;
            }

            // Assign mode colours and the context menu
            string app = _currentRadioInfo.App.ToUpper();
            bool appAllowsModeChange = app.Contains("DXLAB") || app.Contains("COMMANDER") || app.Contains("RIGCTL");
            m = mode.ToUpper();
            if (m == "CW" || m == "CW-R") lblMode.ForeColor = Color.Yellow;
            else if (m == "RTTY" || m == "RTTY-R" || m == "DATA-U" || m == "DATA-L") lblMode.ForeColor = Color.Cyan;
            else if (m == "USB" || m == "LSB") lblMode.ForeColor = Color.Lime;
            else if (m == "FM") lblMode.ForeColor = Color.Orange;
            else lblMode.ForeColor = Color.White;

            lblMode.ContextMenuStrip = appAllowsModeChange ? menuModeSelection : null;
            lblMode.Cursor = appAllowsModeChange ? Cursors.Hand : Cursors.Default;

            // ---- POSITION THE RIGHT SIDE ----
            PositionRightSideControls(S);
        }
        private void lblSource_Paint(object sender, PaintEventArgs e)
        {
            e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            string app = _currentRadioInfo?.App?.ToUpper() ?? "";
            bool isN1MM = app.Contains("N1MM");

            if (isN1MM)
            {
                using (Brush whiteBrush = new SolidBrush(Color.White))
                {
                    StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    e.Graphics.DrawString("N1MM+", lblSource.Font, whiteBrush, lblSource.ClientRectangle, sf);
                }
                return;
            }

            // rigctl reports through a single connection, so one centred line is
            // enough. Lime while the server answers, grey while it is unreachable.
            if (app.Contains("RIGCTL"))
            {
                using (Brush brush = new SolidBrush(hasActiveConnection ? Color.Lime : Color.Gray))
                {
                    StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    e.Graphics.DrawString("RIGCTL", lblSource.Font, brush, lblSource.ClientRectangle, sf);
                }
                return;
            }

            // DXLAB area
            bool cmdReachable = hasActiveConnection;           // comes from the UDP RadioInfo
            bool scReachable = spotCollectorEnabled && isSpotCollectorOnline;

            if (!cmdReachable && !scReachable)
                return;

            string line1 = "DXLAB";
            int totalHeight = lblSource.ClientRectangle.Height;
            int totalWidth = lblSource.ClientRectangle.Width;
            TextFormatFlags flags = TextFormatFlags.NoPadding;

            Size sLine1 = TextRenderer.MeasureText(e.Graphics, line1, lblSource.Font, Size.Empty, flags);
            float y1 = (totalHeight / 2f) - sLine1.Height - 2;
            float y2 = (totalHeight / 2f) + 1;

            using (Brush limeBrush = new SolidBrush(Color.Lime))
            {
                // Line 1 "DXLAB" is always drawn centred
                float x1 = (totalWidth - sLine1.Width) / 2f;
                e.Graphics.DrawString(line1, lblSource.Font, limeBrush, x1, y1);

                // ==========================================
                // NEW: special case when SpotCollector is disabled in the INI
                // ==========================================
                if (!spotCollectorEnabled)
                {
                    if (cmdReachable)
                    {
                        string partCmd = "CMD";
                        Size sCmd = TextRenderer.MeasureText(e.Graphics, partCmd, lblSource.Font, Size.Empty, flags);

                        // Place it exactly centred below DXLAB
                        float xCmd = (totalWidth - sCmd.Width) / 2f;
                        e.Graphics.DrawString(partCmd, lblSource.Font, limeBrush, xCmd, y2);
                    }
                    return; // end the method here, the original code is skipped
                }

                // ==========================================
                // Original code (only executed when spotCollectorEnabled == true)
                // ==========================================
                string part1 = "CMD";
                string separator = "|";
                string part2 = "SC";

                Color cmdColor = cmdReachable ? Color.Lime : Color.Red;
                Color scColor = scReachable ? Color.Lime : Color.Red;
                Color sepColor = Color.Orange;

                Size sPart1 = TextRenderer.MeasureText(e.Graphics, part1, lblSource.Font, Size.Empty, flags);
                Size sSep = TextRenderer.MeasureText(e.Graphics, separator, lblSource.Font, Size.Empty, flags);
                Size sPart2 = TextRenderer.MeasureText(e.Graphics, part2, lblSource.Font, Size.Empty, flags);

                using (Brush cmdBrush = new SolidBrush(cmdColor))
                using (Brush scBrush = new SolidBrush(scColor))
                using (Brush sepBrush = new SolidBrush(sepColor))
                {
                    int line2Width = sPart1.Width + sSep.Width + sPart2.Width;
                    float xStart = (totalWidth - line2Width) / 2f;

                    e.Graphics.DrawString(part1, lblSource.Font, cmdBrush, xStart, y2);
                    e.Graphics.DrawString(separator, lblSource.Font, sepBrush, xStart + sPart1.Width, y2);
                    e.Graphics.DrawString(part2, lblSource.Font, scBrush, xStart + sPart1.Width + sSep.Width, y2);
                }
            }
        }
        private void FuncKey_MouseDown(object sender, MouseEventArgs e)
        {
            if (sender is Button btn && btn.Tag is int index)
            {
                // Read the mode and prepare it for the safe comparison
                string mode = lblMode.Text != null ? lblMode.Text.Trim().ToUpper() : "";
                bool isCw = (mode == "CW" || mode == "CW-R");

                // --- LEFT CLICK: RUN THE MACRO ---
                if (e.Button == MouseButtons.Left)
                {
                    if (isCw)
                    {
                        if (cwKeyConfigs[index] != null)
                        {
                            string macroText = cwKeyConfigs[index].TextOrPath;
                            SendCwToWinKeyer(macroText);
                        }
                    }
                    // Check for all voice modes (phone / SSB)
                    else if (mode == "USB" || mode == "LSB" || mode == "AM" || mode == "FM")
                    {
                        if (phoneKeyConfigs[index] != null)
                        {
                            string audioPath = ProgramFile(phoneKeyConfigs[index].TextOrPath);
                            if (!string.IsNullOrEmpty(audioPath) && File.Exists(audioPath))
                            {
                                voiceQueue.Enqueue(audioPath);
                                ProcessVoiceQueue();  // start processing (if not already running)
                                LogMessage($"Voice-Keyer: {Path.GetFileName(audioPath)} in Queue (F{index + 1})");
                            }
                            else
                            {
                                LogMessage($"Fehler: Audio-Datei nicht gefunden oder leer für F{index + 1}: {audioPath}");
                            }
                        }
                    }
                }
                // --- RIGHT CLICK: PROGRAM THE KEY OR OPEN THE CONTEXT MENU ---
                else if (e.Button == MouseButtons.Right)
                {
                    // Special case: it is the FIRST button (F1 / index 0) AND we are in CW mode
                    if (index == 0 && isCw)
                    {
                        // Make sure the menu exists
                        if (menuCwButton1 == null)
                        {
                            menuCwButton1 = new ContextMenuStrip();
                            var editItem = menuCwButton1.Items.Add("Editieren");
                            editItem.Click += (s, ev) => OpenKeyProgrammerDialog(0);

                            var toggleItem = menuCwButton1.Items.Add("Direkt-CW Zeile einblenden");
                            toggleItem.Click += ToggleDirectCwLine;
                        }

                        // Show the menu exactly at the mouse position of the button
                        menuCwButton1.Show(btn, e.Location);
                    }
                    else
                    {
                        // For all other buttons or when CW is not active: open it as usual
                        OpenKeyProgrammerDialog(index);
                    }
                }
            }
        }
        

        private void OpenKeyProgrammerDialog(int index)
        {
            string mode = lblMode.Text.ToUpper();
            bool isCw = (mode == "CW" || mode == "CW-R");

            // Determine the correct configuration array for pre-filling
            FunctionKeyConfig[] currentConfigs = isCw ? cwKeyConfigs : phoneKeyConfigs;

            Form progForm = new Form
            {
                Text = isCw ? $"F{index + 1} - CW Makro programmieren" : $"F{index + 1} - Voice (WAV) programmieren",
                Size = new Size(400, isCw ? 220 : 250),
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MaximizeBox = false,
                MinimizeBox = false,
                BackColor = Color.FromArgb(35, 35, 35),
                ForeColor = Color.White
            };

            // 1. Label and text box for the caption
            Label lblCap = new Label { Text = "Button Beschriftung (Caption):", Left = 20, Top = 20, Width = 250, ForeColor = Color.Orange };
            TextBox txtCap = new TextBox { Left = 20, Top = 45, Width = 340, Text = currentConfigs[index].Caption, BackColor = Color.FromArgb(50, 50, 50), ForeColor = Color.White };

            // 2. Label and text box for the content (CW text or WAV path)
            Label lblContent = new Label { Text = isCw ? "CW Sendedaten (Makro text):" : "Pfad zur WAV-Datei:", Left = 20, Top = 80, Width = 250, ForeColor = Color.Orange };
            TextBox txtContent = new TextBox { Left = 20, Top = 105, Width = isCw ? 340 : 255, Text = currentConfigs[index].TextOrPath, BackColor = Color.FromArgb(50, 50, 50), ForeColor = Color.White };

            // For voice: the "Browse..." button
            Button btnBrowse = null;
            if (!isCw)
            {
                btnBrowse = new Button
                {
                    Text = "...",
                    Left = 285,
                    Top = 104,
                    Width = 75,
                    Height = 23,
                    BackColor = Color.FromArgb(70, 70, 70),
                    ForeColor = Color.White,
                    FlatStyle = FlatStyle.Flat
                };
                btnBrowse.Click += (s, a) =>
                {
                    using (OpenFileDialog ofd = new OpenFileDialog
                    {
                        Filter = "WAV Dateien (*.wav)|*.wav|Alle Dateien (*.*)|*.*",
                        Title = "WAV Datei für Voice Keyer auswählen"
                    })
                    {
                        if (ofd.ShowDialog() == DialogResult.OK)
                        {
                            txtContent.Text = ofd.FileName;
                        }
                    }
                };
            }

            // 3. OK and cancel buttons
            Button btnOk = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 160, Top = isCw ? 145 : 175, Width = 95, Height = 30, BackColor = Color.FromArgb(60, 60, 60) };
            Button btnCancel = new Button { Text = "Abbrechen", DialogResult = DialogResult.Cancel, Left = 265, Top = isCw ? 145 : 175, Width = 95, Height = 30, BackColor = Color.FromArgb(60, 60, 60) };

            btnOk.FlatAppearance.BorderColor = Color.Lime;
            btnOk.FlatStyle = FlatStyle.Flat;

            // Add the controls to the form
            progForm.Controls.Add(lblCap);
            progForm.Controls.Add(txtCap);
            progForm.Controls.Add(lblContent);
            progForm.Controls.Add(txtContent);
            progForm.Controls.Add(btnOk);
            progForm.Controls.Add(btnCancel);
            if (btnBrowse != null) progForm.Controls.Add(btnBrowse);

            progForm.AcceptButton = btnOk;
            progForm.CancelButton = btnCancel;

            // Show the dialog and evaluate the result
            if (progForm.ShowDialog() == DialogResult.OK)
            {
                // After clicking OK we assign the new texts to the correct array
                currentConfigs[index].Caption = string.IsNullOrWhiteSpace(txtCap.Text) ? $"F{index + 1}" : txtCap.Text;
                currentConfigs[index].TextOrPath = txtContent.Text;

                // Update the button text in the UI immediately
                btnFuncKeys[index].Text = currentConfigs[index].Caption;

                // Write it permanently to the INI
                SaveFunctionKeysToIni();

                LogMessage($"Taste F{index + 1} ({mode}) erfolgreich gespeichert und in INI geschrieben.");
            }
        }
        private void LogMessage(string message)
        {
            if (txtLog.InvokeRequired)
            {
                txtLog.BeginInvoke(new Action(() => LogMessage(message)));
                return;
            }
            txtLog.AppendText(message + Environment.NewLine);
        }
        private void SaveFunctionKeysToIni()
        {
            try
            {
                var cw = new Dictionary<string, string>();
                var phone = new Dictionary<string, string>();

                for (int i = 0; i < 6; i++)
                {
                    cw[$"F{i + 1}_Caption"] = cwKeyConfigs[i].Caption;
                    cw[$"F{i + 1}_Value"] = cwKeyConfigs[i].TextOrPath;
                    phone[$"F{i + 1}_Caption"] = phoneKeyConfigs[i].Caption;
                    phone[$"F{i + 1}_Value"] = phoneKeyConfigs[i].TextOrPath;
                }

                // Both sections in one write operation into the shared config.ini
                ConfigIni.WriteSections(new Dictionary<string, IDictionary<string, string>>
                {
                    { "CW", cw },
                    { "PHONE", phone }
                });
            }
            catch (Exception ex)
            {
                LogMessage($"Fehler beim Speichern der INI: {ex.Message}");
            }
        }

        private void LoadFunctionKeysFromIni()
        {
            try
            {
                ImportLegacyIniOnce();

                var cw = ConfigIni.ReadSection("CW");
                var phone = ConfigIni.ReadSection("PHONE");

                for (int i = 0; i < 6; i++)
                {
                    string caption, value;

                    if (cw.TryGetValue($"F{i + 1}_Caption", out caption)) cwKeyConfigs[i].Caption = caption;
                    if (cw.TryGetValue($"F{i + 1}_Value", out value)) cwKeyConfigs[i].TextOrPath = value;

                    if (phone.TryGetValue($"F{i + 1}_Caption", out caption)) phoneKeyConfigs[i].Caption = caption;
                    if (phone.TryGetValue($"F{i + 1}_Value", out value)) phoneKeyConfigs[i].TextOrPath = value;
                }
            }
            catch (Exception ex)
            {
                LogMessage($"Fehler beim Laden der INI: {ex.Message}");
            }
        }

        // Imports an old functionkey.ini once into config.ini
        // so that existing assignments are not lost.
        private void ImportLegacyIniOnce()
        {
            string legacy = ProgramFile("functionkey.ini");
            if (!File.Exists(legacy)) return;
            if (ConfigIni.ReadSection("CW").Count > 0) return;

            string currentSection = "";
            var cw = new Dictionary<string, string>();
            var phone = new Dictionary<string, string>();

            foreach (string raw in File.ReadAllLines(legacy))
            {
                string trimmed = raw.Trim();
                if (trimmed.Length == 0) continue;

                if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                {
                    currentSection = trimmed.Substring(1, trimmed.Length - 2).Trim().ToUpperInvariant();
                    continue;
                }

                string[] parts = trimmed.Split(new[] { '=' }, 2);
                if (parts.Length < 2) continue;

                if (currentSection == "CW") cw[parts[0].Trim()] = parts[1].Trim();
                else if (currentSection == "PHONE") phone[parts[0].Trim()] = parts[1].Trim();
            }

            var sections = new Dictionary<string, IDictionary<string, string>>();
            if (cw.Count > 0) sections["CW"] = cw;
            if (phone.Count > 0) sections["PHONE"] = phone;
            if (sections.Count > 0) ConfigIni.WriteSections(sections);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            isClosing = true;

            try
            {
                if (_wkController != null && _wkController.IsConnected)
                {
                    _wkController.SaveSettings();   // save the speed on close
                }
            }
            catch { }

            _wkController?.Dispose();

            ReleasePttOnExit();

            waveOut?.Stop();
            waveOut?.Dispose();
            audioReader?.Dispose();

            isListening = false;
            udpListener?.Close();
            StopCatPolling();
            base.OnFormClosing(e);
           
        }
        private void SendPttCommand(bool pttOn)
        {
            // No PTT activity any more while the form is shutting down
            if (isClosing || IsDisposed || Disposing) return;

            // VOX needs no control signal. A COM mode without a configured port
            // also means plain VOX operation.
            string mode = pttMode;
            if (mode == "COM" && string.IsNullOrWhiteSpace(pttPort)) mode = "VOX";

            if (mode != "VOX") pttIsActive = pttOn;

            try
            {
                switch (mode)
                {
                    case "COM":
                        SetPttOnComPort(pttOn);
                        break;

                    case "RIGCTL":
                        SendPttToRigctl(pttOn);
                        break;

                    case "COMMANDER":
                        if (_controller == null) return;
                        if (pttOn) _controller.SetTX();
                        else _controller.SetRX();
                        break;
                }
            }
            catch (Exception ex)
            {
                LogMessage($"PTT-Fehler ({mode}): {ex.Message}");
            }
        }

        private void SetPttOnComPort(bool pttOn)
        {
            lock (pttLock)
            {
                if (pttSerialPort == null)
                {
                    pttSerialPort = new SerialPort(pttPort)
                    {
                        BaudRate = 9600,
                        Parity = Parity.None,
                        DataBits = 8,
                        StopBits = StopBits.One,
                        Handshake = Handshake.None,
                        ReadTimeout = 500,
                        WriteTimeout = 500
                    };
                    pttSerialPort.Open();
                    System.Diagnostics.Debug.WriteLine($"[PTT] COM-Port {pttPort} geöffnet");
                }

                // Some interfaces key the transmitter on a low level
                bool level = pttInverted ? !pttOn : pttOn;

                if (string.Equals(pttLine, "DTR", StringComparison.OrdinalIgnoreCase))
                    pttSerialPort.DtrEnable = level;
                else
                    pttSerialPort.RtsEnable = level;
            }
        }

        private void SendPttToRigctl(bool pttOn)
        {
            using (var client = new TcpClient())
            {
                // A rigctl server that is not running must not block the voice queue
                // or the shutdown for long.
                Task connect = client.ConnectAsync(pttHost, pttRigctlPort);
                if (!connect.Wait(1000))
                    throw new TimeoutException($"rigctl {pttHost}:{pttRigctlPort} antwortet nicht");

                using (NetworkStream stream = client.GetStream())
                {
                    // Hamlib rigctl network protocol: "T 1" keys the transmitter,
                    // "T 0" returns to receive.
                    byte[] command = Encoding.ASCII.GetBytes(pttOn ? "T 1\n" : "T 0\n");
                    stream.Write(command, 0, command.Length);
                    stream.Flush();

                    // Read the answer ("RPRT 0") but never block the voice queue for long
                    client.ReceiveTimeout = 500;
                    byte[] buffer = new byte[64];
                    try { stream.Read(buffer, 0, buffer.Length); } catch { }
                }
            }
        }

        private void ReleasePttAndClosePort()
        {
            lock (pttLock)
            {
                try
                {
                    if (pttSerialPort != null && pttSerialPort.IsOpen)
                    {
                        // Put the line back to the inactive level so the radio returns to RX
                        bool inactiveLevel = pttInverted;

                        if (string.Equals(pttLine, "DTR", StringComparison.OrdinalIgnoreCase))
                            pttSerialPort.DtrEnable = inactiveLevel;
                        else
                            pttSerialPort.RtsEnable = inactiveLevel;
                    }
                }
                catch { }

                try { pttSerialPort?.Close(); } catch { }
                pttSerialPort?.Dispose();
                pttSerialPort = null;
            }
        }

        /// <summary>
        /// Releases the transmitter when the program closes. rigctl and Commander
        /// keep the PTT state on the server side, so they need an explicit "off".
        /// </summary>
        private void ReleasePttOnExit()
        {
            string mode = pttMode;
            if (mode == "COM" && string.IsNullOrWhiteSpace(pttPort)) mode = "VOX";

            if (pttIsActive)
            {
                try
                {
                    if (mode == "RIGCTL")
                        SendPttToRigctl(false);
                    else if (mode == "COMMANDER")
                        _controller?.SetRX();
                }
                catch { }

                pttIsActive = false;
            }

            ReleasePttAndClosePort();
        }
        private void SendCwToWinKeyer(string textToSend, bool isAbort = false)
        {
            // If not connected yet or the port changed, set the port and open it
            if (_wkController.PortName != widgetWinKeyerPort)
            {
                _wkController.SetPort(widgetWinKeyerPort);
            }

            if (!_wkController.IsConnected)
            {
                if (string.IsNullOrEmpty(widgetWinKeyerPort) || widgetWinKeyerPort.Equals("NONE", StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show("Kein WinKeyer COM-Port in den Einstellungen konfiguriert!");
                    return;
                }
                _wkController.Open();
            }

            if (isAbort)
            {
                // 0x03 is the abort byte for the WinKeyer
                _wkController.SendRaw(new byte[] { 0x03 });
            }
            else
            {
                _wkController.SendText(textToSend);
            }
        }


        // Helper class for the transparent panel background so dragging works
        public class TransparentPanel : Panel
        {
            private const int WM_NCHITTEST = 0x84;
            private const int HTTRANSPARENT = -1;

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_NCHITTEST)
                {
                    m.Result = (IntPtr)HTTRANSPARENT;
                    return;
                }
                base.WndProc(ref m);
            }
        }
        // Structure for the key assignment
        public class FunctionKeyConfig
        {
            public string Caption { get; set; } = "";
            public string TextOrPath { get; set; } = "";
        }
        // Helper class for storing the filter state
        public class ClusterFilterState
        {
            public string Mode { get; set; } = "ALL";
            public List<string> CustomBands { get; set; } = new List<string>();
        }
        public static class ArrayExtensions
        {
            /// <summary>
            /// Assigns a value to every element of the given array (compatibility for .NET Framework 4.x).
            /// Example:
            /// instead of Array.Fill(array, " ")
            /// use ArrayExtensions.Fill(array, " ")
            ///
            /// </summary>
            public static void Fill<T>(T[] array, T value)
            {
                if (array == null) throw new ArgumentNullException(nameof(array));

                for (int i = 0; i < array.Length; i++)
                {
                    array[i] = value;
                }
            }
        }

    }
}
