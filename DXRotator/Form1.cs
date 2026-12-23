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
//  Development log
// -------------------------------------------------------------------------------------
//
//  2026-05-08: garbage collection clean-up
//      Errors caused by a faulty garbage collection were fixed. After two days of
//      intense testing they did not occur again and the program runs stable.
//
//  2026-05-10: UDP support added
//      Currently the connection to DXView only works in the direction DXView to this
//      program. For the opposite direction it is still unknown which packets DXView
//      expects and on which port it sends them. The manual says that N1MM Rotor sends
//      the current position on port 13010 in the format rotorName@bearing. Formats
//      tested so far were 7@123, rotor7@123, 7@123.0, 7@123,0 and others; none of
//      them worked, neither on the configured UDP port, nor on the dynamic UDP port,
//      nor on the fixed port 13010. For now it is left as it is, in order to find out
//      in which format and on which port N1MM Rotor sends the status data. This is
//      not easy because the rotor is not N1MM compatible.
//      A Wireshark capture of the traffic shows that N1MM Rotor sends the format
//      "name @ rotorbearing" on port 13010, which does not work either. Maybe the
//      rotor name is not the name the program sends in the XML below <rotor>7</rotor>.
//      For now it stays like this: N1MM and DXView towards DX Rotator works and the
//      current bearing is shown in DX Rotator. In DXView the display is only correct
//      as long as the rotor is turned from DXView; after turning manually or through
//      DX Rotator the DXView display is no longer correct.
//
//  2026-05-25: default rotor values taken from rotators.ini
//      rotators.ini stores the default values for different rotors. The configuration
//      dialog now offers a combo box to select a preset; the values are filled in
//      automatically after the selection but can still be edited manually.
//
//  2026-05-26: telnet DX cluster connection
//      Connection to a cluster; the parameters are part of the configuration dialog.
//      The connection provides the following functions:
//      - Establishing the DX cluster connection.
//      - Showing the last 10-50 spots directly on the map with a marker and the call
//        sign. Large countries such as the USA, Canada, Australia and Brazil are
//        evaluated and the call is placed in the correct call area based on the digit
//        in the call. The number of spots is configurable. For the USA this is a bit
//        imprecise but sufficient for the purpose (a call sign database as used by
//        N1MM would be more exact).
//      - Showing the complete spot when the mouse hovers over the marker. Several
//        messages in the same DXCC entity or area are shown one below the other.
//      - Double click and right click on the marker also turn the antenna.
//        Stations from Japan are now shown in the correct district; the file
//        "Entidades DXCC.csv" was adjusted accordingly.
//
//  2026-06-13: status bar
//      The status bar is bound to the map as a widget, which allows simple transceiver
//      control with N1MM+ (frequency only) and DXLab Commander. DX spots can be
//      filtered through the status bar. A right click on a spot on the map opens a
//      menu to turn the rotor and to set the transceiver frequency (when connected to
//      N1MM or DXLab). The status bar also has six function keys for a CW keyer and a
//      voice keyer; the keyer switches automatically between voice and CW. Both
//      keyers were not finished at that time. The CW keyer is complete, the voice
//      keyer as well, but it probably needs special settings on the FTDX10; tests will
//      follow once those settings are known. At the moment the voice keyer is without
//      function.
//
//  2026-07-02: SpotCollector integrated
//      The SC spots are evaluated in addition to the telnet spots and added to the
//      current spot list. When telnet and SC are both active, both sources are used;
//      the combined spots are sorted by date/time and the most recent ones are shown
//      according to the configured number of spots.
//
//  2026-07-09: direct CW keyer completed
//      Started and stopped with a right click on the first function key of the keyer.
//      Text is sent word by word, i.e. as soon as a space is entered the last word is
//      sent to the WinKeyer. The direct CW bar holds 60 characters and wraps
//      automatically at the end of the line. While typing, the characters are shown in
//      red and can still be removed with backspace. After the space the word is put
//      into the output queue, handed to the WinKeyer and marked green; from then on it
//      cannot be edited any more. Paste/insert into the line is not implemented yet.
//      Cancel stops the running transmission immediately and clears all previous
//      input. The CW speed can be changed with the mouse wheel on one of the function
//      keys or on the WPM display of the direct keyer; the initial speed is 24 WPM
//      (tempo 120).
//
//      In addition, the spot context menu now offers changing only the frequency
//      (without turning the rotor). The voice keyer was added; it plays wave files.
// -------------------------------------------------------------------------------------


















using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using System.Threading;
using Timer = System.Windows.Forms.Timer;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Diagnostics;

namespace DXRotator
{
    public partial class Form1 : Form
    {
       
        private string currentLanguage = "de";

        private static readonly Dictionary<string, Dictionary<string, string>> Translations =
            new Dictionary<string, Dictionary<string, string>>
        {
            ["de"] = new Dictionary<string, string>
            {
                ["Configuration"] = "⚙ Konfiguration",
                ["Language"] = "Sprache:",
                ["German"] = "Deutsch",
                ["English"] = "English",
                ["Spanish"] = "Español",
                ["UserLocation"] = "Benutzer & Standort",
                ["Callsign"] = "Callsign:",
                ["Locator"] = "Locator:",
                ["PcClock"] = "PC-Uhrzeit:",
                ["PcClockAuto"] = "Automatisch (Windows-Zeitzone)",
                ["PcClockUtc"] = "PC-Uhr läuft auf UTC",
                ["RotorInterface"] = "Rotor-Schnittstelle",
                ["RotorType"] = "Rotor Typ:",
                ["SelectPreset"] = "--- Standard wählen ---",
                ["ComPort"] = "COM Port:",
                ["BaudRate"] = "Baudrate:",
                ["QueryCommand"] = "Query Cmd:",
                ["MoveCommand"] = "Move Cmd:",
                ["FilePaths"] = "Dateipfade",
                ["DXCCCsv"] = "DXCC CSV:",
                ["DayImage"] = "Tag-Bild:",
                ["NightImage"] = "Nacht-Bild:",
                ["DXCluster"] = "DX Cluster",
                ["ClusterHost"] = "Cluster Host:",
                ["ClusterPort"] = "Cluster Port:",
                ["LoginCommand"] = "Login Cmd:",
                ["MaxSpots"] = "Max Spots:",
                ["SpotCollector"] = "SpotCollector (Web-Schnittstelle)",
                ["SpotCollectorInclude"] = "SpotCollector Spots einbeziehen",
                ["SpotCollectorHost"] = "SC Web Host:",
                ["SpotCollectorPort"] = "SC Web Port:",
                ["UdpInterface"] = "UDP Interface",
                ["UdpEnable"] = "UDP aktivieren",
                ["UdpPort"] = "UDP Port:",
                ["UdpTargetIp"] = "UDP Target IP:",
                ["KeyerAudio"] = "Keyer & Audio (Statuszeile)",
                ["WinKeyerPort"] = "WinKeyer Port:",
                ["VoiceKeyerAudio"] = "Voice-Keyer Audio:",
                ["DefaultSoundCard"] = "Windows-Standard (Default Mapper)",
                ["PttControl"] = "PTT-Steuerung",
                ["PttMode"] = "PTT-Modus:",
                ["PttVox"] = "VOX (kein PTT-Signal)",
                ["PttCom"] = "COM-Port (RTS/DTR)",
                ["PttRigctl"] = "rigctl-Server (Hamlib)",
                ["PttCommander"] = "DXLab Commander",
                ["PttPort"] = "PTT COM-Port:",
                ["PttLine"] = "Leitung:",
                ["PttInverted"] = "PTT invertieren",
                ["PttHost"] = "rigctl Host:",
                ["PttRigctlPort"] = "rigctl Port:",
                ["CatControl"] = "CAT-Steuerung",
                ["CatMode"] = "CAT-Quelle:",
                ["CatAuto"] = "Automatisch (N1MM+ / DXLab)",
                ["CatRigctl"] = "rigctl-Server (Hamlib)",
                ["NoPort"] = "--- kein Port ---",
                ["PortNotAvailable"] = "(nicht vorhanden)",
                ["Cancel"] = "Abbrechen",
                ["SaveRestart"] = "Speichern & Restart",
                ["InvalidLocator"] = "Ungültiger Locator! (6, 8 oder 10 Zeichen erwartet, z.B. FK49om)",
                ["RotorError"] = "Rotor Fehler",
                ["CsvError"] = "Allgemeiner CSV Fehler",
                ["SaveError"] = "Fehler beim Speichern der INI",
                ["ShortPath"] = "Short Path",
                ["LongPath"] = "Long Path",
                ["OnlyQsy"] = "Nur Frequenz",
                ["DxEntity"] = "DX ENTITY",
                ["UtcTime"] = "UTC TIME",
                ["RotorBearing"] = "ROTOR BEARING",
                ["HighSeas"] = "High Seas / Ocean",
                ["MoveMouse"] = "Move mouse to explore"
            },
            ["en"] = new Dictionary<string, string>
            {
                ["Configuration"] = "⚙ Configuration",
                ["Language"] = "Language:",
                ["German"] = "German",
                ["English"] = "English",
                ["Spanish"] = "Spanish",
                ["UserLocation"] = "User & Location",
                ["Callsign"] = "Callsign:",
                ["Locator"] = "Locator:",
                ["PcClock"] = "PC clock:",
                ["PcClockAuto"] = "Automatic (Windows time zone)",
                ["PcClockUtc"] = "PC clock runs on UTC",
                ["RotorInterface"] = "Rotor Interface",
                ["RotorType"] = "Rotor type:",
                ["SelectPreset"] = "--- Select preset ---",
                ["ComPort"] = "COM Port:",
                ["BaudRate"] = "Baud rate:",
                ["QueryCommand"] = "Query cmd:",
                ["MoveCommand"] = "Move cmd:",
                ["FilePaths"] = "File Paths",
                ["DXCCCsv"] = "DXCC CSV:",
                ["DayImage"] = "Day image:",
                ["NightImage"] = "Night image:",
                ["DXCluster"] = "DX Cluster",
                ["ClusterHost"] = "Cluster host:",
                ["ClusterPort"] = "Cluster port:",
                ["LoginCommand"] = "Login cmd:",
                ["MaxSpots"] = "Max spots:",
                ["SpotCollector"] = "SpotCollector (Web Interface)",
                ["SpotCollectorInclude"] = "Include SpotCollector spots",
                ["SpotCollectorHost"] = "SC web host:",
                ["SpotCollectorPort"] = "SC web port:",
                ["UdpInterface"] = "UDP Interface",
                ["UdpEnable"] = "Enable UDP",
                ["UdpPort"] = "UDP port:",
                ["UdpTargetIp"] = "UDP target IP:",
                ["KeyerAudio"] = "Keyer & Audio (Status Line)",
                ["WinKeyerPort"] = "WinKeyer port:",
                ["VoiceKeyerAudio"] = "Voice-keyer audio:",
                ["DefaultSoundCard"] = "Windows default (Default Mapper)",
                ["PttControl"] = "PTT Control",
                ["PttMode"] = "PTT mode:",
                ["PttVox"] = "VOX (no PTT signal)",
                ["PttCom"] = "COM port (RTS/DTR)",
                ["PttRigctl"] = "rigctl server (Hamlib)",
                ["PttCommander"] = "DXLab Commander",
                ["PttPort"] = "PTT COM port:",
                ["PttLine"] = "Line:",
                ["PttInverted"] = "Invert PTT",
                ["PttHost"] = "rigctl host:",
                ["PttRigctlPort"] = "rigctl port:",
                ["CatControl"] = "CAT Control",
                ["CatMode"] = "CAT source:",
                ["CatAuto"] = "Automatic (N1MM+ / DXLab)",
                ["CatRigctl"] = "rigctl server (Hamlib)",
                ["NoPort"] = "--- no port ---",
                ["PortNotAvailable"] = "(not available)",
                ["Cancel"] = "Cancel",
                ["SaveRestart"] = "Save & Restart",
                ["InvalidLocator"] = "Invalid locator! (6, 8 or 10 characters required, e.g. FK49om)",
                ["RotorError"] = "Rotor error",
                ["CsvError"] = "General CSV error",
                ["SaveError"] = "Error saving INI",
                ["ShortPath"] = "Short Path",
                ["LongPath"] = "Long Path",
                ["OnlyQsy"] = "Frequency only",
                ["DxEntity"] = "DX ENTITY",
                ["UtcTime"] = "UTC TIME",
                ["RotorBearing"] = "ROTOR BEARING",
                ["HighSeas"] = "High Seas / Ocean",
                ["MoveMouse"] = "Move mouse to explore"
            },
            ["es"] = new Dictionary<string, string>
            {
                ["Configuration"] = "⚙ Configuración",
                ["Language"] = "Idioma:",
                ["German"] = "Alemán",
                ["English"] = "Inglés",
                ["Spanish"] = "Español",
                ["UserLocation"] = "Usuario y ubicación",
                ["Callsign"] = "Indicativo:",
                ["Locator"] = "Locator:",
                ["PcClock"] = "Reloj del PC:",
                ["PcClockAuto"] = "Automático (zona horaria de Windows)",
                ["PcClockUtc"] = "Reloj del PC en UTC",
                ["RotorInterface"] = "Interfaz del rotor",
                ["RotorType"] = "Tipo de rotor:",
                ["SelectPreset"] = "--- Seleccionar ajuste ---",
                ["ComPort"] = "Puerto COM:",
                ["BaudRate"] = "Baudios:",
                ["QueryCommand"] = "Comando consulta:",
                ["MoveCommand"] = "Comando giro:",
                ["FilePaths"] = "Rutas de archivos",
                ["DXCCCsv"] = "DXCC CSV:",
                ["DayImage"] = "Imagen diurna:",
                ["NightImage"] = "Imagen nocturna:",
                ["DXCluster"] = "DX Cluster",
                ["ClusterHost"] = "Servidor cluster:",
                ["ClusterPort"] = "Puerto cluster:",
                ["LoginCommand"] = "Comando login:",
                ["MaxSpots"] = "Máx. spots:",
                ["SpotCollector"] = "SpotCollector (interfaz web)",
                ["SpotCollectorInclude"] = "Incluir spots de SpotCollector",
                ["SpotCollectorHost"] = "Host web SC:",
                ["SpotCollectorPort"] = "Puerto web SC:",
                ["UdpInterface"] = "Interfaz UDP",
                ["UdpEnable"] = "Activar UDP",
                ["UdpPort"] = "Puerto UDP:",
                ["UdpTargetIp"] = "IP destino UDP:",
                ["KeyerAudio"] = "Keyer y audio (barra de estado)",
                ["WinKeyerPort"] = "Puerto WinKeyer:",
                ["VoiceKeyerAudio"] = "Audio voice-keyer:",
                ["DefaultSoundCard"] = "Predeterminada de Windows",
                ["PttControl"] = "Control PTT",
                ["PttMode"] = "Modo PTT:",
                ["PttVox"] = "VOX (sin señal PTT)",
                ["PttCom"] = "Puerto COM (RTS/DTR)",
                ["PttRigctl"] = "Servidor rigctl (Hamlib)",
                ["PttCommander"] = "DXLab Commander",
                ["PttPort"] = "Puerto COM PTT:",
                ["PttLine"] = "Línea:",
                ["PttInverted"] = "Invertir PTT",
                ["PttHost"] = "Host rigctl:",
                ["PttRigctlPort"] = "Puerto rigctl:",
                ["CatControl"] = "Control CAT",
                ["CatMode"] = "Fuente CAT:",
                ["CatAuto"] = "Automático (N1MM+ / DXLab)",
                ["CatRigctl"] = "Servidor rigctl (Hamlib)",
                ["NoPort"] = "--- sin puerto ---",
                ["PortNotAvailable"] = "(no disponible)",
                ["Cancel"] = "Cancelar",
                ["SaveRestart"] = "Guardar y reiniciar",
                ["InvalidLocator"] = "¡Locator no válido! (Se requieren 6, 8 o 10 caracteres, p. ej. FK49om)",
                ["RotorError"] = "Error del rotor",
                ["CsvError"] = "Error general de CSV",
                ["SaveError"] = "Error al guardar el INI",
                ["ShortPath"] = "Ruta corta",
                ["LongPath"] = "Ruta larga",
                ["OnlyQsy"] = "Solo frecuencia",
                ["DxEntity"] = "ENTIDAD DX",
                ["UtcTime"] = "HORA UTC",
                ["RotorBearing"] = "RUMBO ROTOR",
                ["HighSeas"] = "Alta mar / Océano",
                ["MoveMouse"] = "Mover el ratón para explorar"
            }
        };

        private string T(string key)
        {
            if (Translations.ContainsKey(currentLanguage) &&
                Translations[currentLanguage].TryGetValue(key, out string value))
                return value;
            return Translations["de"].ContainsKey(key) ? Translations["de"][key] : key;
        }

        private string currentLandInfo;
        private Bitmap imgDay, imgNight, imgBackground;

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

        // --- Variables that are loaded from the INI file ---
        private string myCall = "NOCALL";
        private string homeLocator = "FK49om";
        private string dxccPath = "Entidades DXCC.CSV";
        private string dayPath = "day.jpg";
        private string nightPath = "night.jpg";
        private string comPortName = "COM12";
        private int comBaudRate = 1200;
        private string cmdQuery = "C\r";
        private string cmdMove = "M{0:D3}\r";
        private string activeWinKeyerPort = "COM4";
        private int activeSoundCardId = -1;

        // Time basis for the day/night map and the UTC clock (see SunCalculator):
        // "auto" = Windows clock and Windows time zone match (normal Windows setup)
        // "utc"  = the PC clock was set to UTC manually, Windows time zone left unchanged
        private string pcClockMode = SunCalculator.ClockAuto;

        // PTT control of the status line (VOX, COM port, rigctl or Commander)
        private string activePttMode = "VOX";
        private string activePttPort = "";
        private string activePttLine = "RTS";
        private bool activePttInverted = false;
        private string activePttHost = "127.0.0.1";
        private int activePttRigctlPort = 4532;

        // CAT control of the status line: automatic through N1MM+/DXLab packets
        // or through a rigctl (Hamlib) server
        private string activeCatMode = "AUTO";
        private string activeCatHost = "127.0.0.1";
        private int activeCatRigctlPort = 4532;

        // -----------------------------------------------------
        // DX cluster
        private string dxClusterHost = "127.0.0.1";
        private int dxClusterPort = 7373;
        private string dxClusterLogin = "callsign\r";
        private int maxDxSpots = 10;

        private double lonOffset = 0;
        private Point mousePos = new Point(0, 0);
        private double currentBearingSP, currentBearingLP, distSP, distLP;
        private List<DXCCData> dxccList = new List<DXCCData>();
        private DXCCData selectedDXCC;
        private ContextMenuStrip mapContextMenu;
        private double actualRotorHeading = 0;
        private SerialPort rotorPort;
        private System.Windows.Forms.Timer rotorUpdateTimer;
        private double targetHeading = -1;
        private bool isRotating = false;
        private Rectangle gearBtnRect;

        // SpotCollector

        private bool useSpotCollector = true; // The check box in the dialog
        private string spotCollectorHost = "localhost"; // e.g. taken from the configuration
        private int spotCollectorPort = 8888; // The configurable port from the configuration

        // Global variables for the SpotCollector task
        private string lastHtmlHash = "";
        private readonly HttpClient httpClient = new HttpClient();

        // UDP:
        // --- UDP rotor interface ---
        private UdpClient udpClient;
        private IPEndPoint lastUdpSender;
        private IPEndPoint fixedUdpTarget;
        private bool udpEnabled = true;
        private int udpPort = 12040;
        private string udpTargetIp = "127.0.0.1";
        // Rotor presets
        private Dictionary<string, RotorPreset> rotorPresets = new Dictionary<string, RotorPreset>();
        // DX cluster
        private TcpClient dxClusterClient;
        private StreamReader dxReader;
        private StreamWriter dxWriter;

        // DX cluster
        private List<DXSpot> allDxSpots = new List<DXSpot>();     // NEW: all spots
        private List<DXSpot> dxSpots = new List<DXSpot>();        // Only the filtered ones for display

        private string lastFilterMode = "ALL";
        private double lastFilterFreq = 0.0;
        private List<string> lastFilterBands = new List<string>();
        private string lastSpotFilterString = "ALL";   // NEW: for saving and loading


        private List<DXSpot> hoveredSpots = new List<DXSpot>();

        [DllImport("winmm.dll", CharSet = CharSet.Auto)]
        private static extern int waveOutGetDevCaps(IntPtr uDeviceID, ref WAVEOUTCAPS pwoc, int cbwoc);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct WAVEOUTCAPS
        {
            public short wMid;
            public short wPid;
            public int vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szPname; // Name of the sound card
            public uint dwFormats;
            public short wChannels;
            public short wReserved1;
            public int dwSupport;
        }

        [DllImport("winmm.dll")]
        private static extern int waveOutGetNumDevs();

        // The status widget runs inside the same process (formerly a separate EXE).
        private Widget.StatusWidgetForm statusWidget;

        private List<string> GetSoundCards()
        {
            List<string> devices = new List<string>();
            // Query the Win32 API
            int numDevs = waveOutGetNumDevs();

            for (int i = 0; i < numDevs; i++)
            {
                WAVEOUTCAPS caps = new WAVEOUTCAPS();
                if (waveOutGetDevCaps((IntPtr)i, ref caps, Marshal.SizeOf(caps)) == 0)
                {
                    devices.Add(caps.szPname);
                }
            }
            return devices;
        }

        /// <summary>
        /// Serial ports that currently exist on this machine, sorted by port
        /// number so that COM2 comes before COM10.
        /// </summary>
        private static List<string> GetComPorts()
        {
            List<string> ports = new List<string>();

            try
            {
                foreach (string name in SerialPort.GetPortNames())
                {
                    // Some drivers report a trailing character (e.g. "COM3\0")
                    string port = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();

                    if (port.Length > 0 &&
                        !ports.Any(p => string.Equals(p, port, StringComparison.OrdinalIgnoreCase)))
                    {
                        ports.Add(port);
                    }
                }
            }
            catch { }

            return ports
                .OrderBy(ComPortNumber)
                .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        // Numeric part of a port name ("COM10" -> 10); unknown names go last
        private static int ComPortNumber(string portName)
        {
            string digits = new string((portName ?? "").Where(char.IsDigit).ToArray());
            int number;
            return int.TryParse(digits, out number) ? number : int.MaxValue;
        }

        /// <summary>
        /// Adds a COM port selection box. Only ports present in the system are
        /// offered; a port that is saved but currently missing stays selectable
        /// so that saving does not silently overwrite it.
        /// </summary>
        private ComboBox AddComPortSetting(Form f, string label, string currentVal,
            Action<string> updateAction, ref int y, string noneValue, int left, int width)
        {
            Label lbl = new Label()
            {
                Text = label,
                Left = 25,
                Top = y + 4,
                Width = left - 25,
                Height = 20
            };
            f.Controls.Add(lbl);

            ComboBox cb = new ComboBox()
            {
                Left = left,
                Top = y,
                Width = width,
                DropDownStyle = ComboBoxStyle.DropDownList
            };

            // Items and the values behind them are kept in parallel lists,
            // because the "not available" entry shows a suffix.
            List<string> values = new List<string> { noneValue };

            cb.Items.Add(T("NoPort"));
            foreach (string port in GetComPorts())
            {
                cb.Items.Add(port);
                values.Add(port);
            }

            string configured = (currentVal ?? "").Trim();
            bool savedPort = configured.Length > 0 &&
                             !string.Equals(configured, noneValue, StringComparison.OrdinalIgnoreCase);

            if (savedPort && !values.Any(v => string.Equals(v, configured, StringComparison.OrdinalIgnoreCase)))
            {
                cb.Items.Add(configured + " " + T("PortNotAvailable"));
                values.Add(configured);
            }

            int index = 0;
            if (savedPort)
            {
                int found = values.FindIndex(v => string.Equals(v, configured, StringComparison.OrdinalIgnoreCase));
                if (found >= 0) index = found;
            }
            cb.SelectedIndex = index;

            cb.SelectedIndexChanged += (s, e) =>
            {
                if (cb.SelectedIndex >= 0 && cb.SelectedIndex < values.Count)
                    updateAction(values[cb.SelectedIndex]);
            };

            f.Controls.Add(cb);
            y += 26;

            return cb;
        }

        private static readonly (string Name, double Start, double End)[] Bands ={
    ("160m", 1.8, 2.0),
    ("80m", 3.5, 4.0),
    ("60m", 5.0, 5.45),
    ("40m", 7.0, 7.3),
    ("30m", 10.1, 10.15),
    ("20m", 14.0, 14.35),
    ("17m", 18.068, 18.168),
    ("15m", 21.0, 21.45),
    ("12m", 24.89, 24.99),
    ("10m", 28.0, 29.7),
    ("6m", 50.0, 54.0),
    ("4m", 70.0, 71.0)
};


        public Form1()
        {
            // 1. Load the configuration first
            LoadConfig();
            currentLandInfo = Translations.ContainsKey(currentLanguage)
                ? Translations[currentLanguage]["MoveMouse"]
                : "Move mouse to explore";
            LoadRotorPresets();
            InitializeComponent();
            this.Text = $"DX-Center - {myCall}";
            this.DoubleBuffered = true;
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.MaximizeBox = true;
            this.ClientSize = new Size(1024, 512);
            this.MinimumSize = new Size(800, 500);
            this.FormBorderStyle = FormBorderStyle.Sizable;

            // 2. Set the home position
            var (latH, lonH) = LocatorToCoords(homeLocator);
            lonOffset = lonH;

            // 3. Load the data using the paths from the INI file
            LoadImages();
            UpdateGlobalMap();
            LoadDXCCFromCSV(dxccPath);
            // 3a. Start the DX cluster thread
            StartDxCluster();
            // 3b. Start SpotCollector
          

            // 4. UI timer
            var clockTimer = new Timer { Interval = 1000 };
            clockTimer.Tick += (s, e) => {
                this.Invalidate();
                if (GetUtcNow().Second == 0) UpdateGlobalMap();
            };
            clockTimer.Start();

            // 5. Rotor initialization (values from the INI file)
            // An empty port means "no rotor"; the query and move code already
            // tolerate a missing port, so only create it when one is configured.
            if (!string.IsNullOrWhiteSpace(comPortName))
            {
                rotorPort = new SerialPort(comPortName, comBaudRate, Parity.None, 8, StopBits.One);
                try { rotorPort.Open(); }
                catch (Exception ex) { MessageBox.Show($"{T("RotorError")} ({comPortName}): " + ex.Message); }
            }

            rotorUpdateTimer = new Timer { Interval = 2000 };
            rotorUpdateTimer.Tick += (s, e) => QueryRotorPosition();
            rotorUpdateTimer.Start();

            if (udpEnabled)
            {
                StartUdpServer();
            }

            // Context menu and events
            mapContextMenu = new ContextMenuStrip();
            mapContextMenu.Items.Add("Rotor -> " + T("ShortPath"), null, (s, e) => StartRotor(currentBearingSP));
            mapContextMenu.Items.Add("Rotor -> " + T("LongPath"), null, (s, e) => StartRotor(currentBearingLP));

            this.MouseMove += Form1_MouseMove;
            this.MouseClick += Form1_MouseClick;
            this.MouseDoubleClick += Form1_MouseDoubleClick;

            this.Shown += (s, e) => StartAndSyncStatusWidget();
            this.Move += (s, e) => PositionStatusWidget();
            this.Resize += (s, e) => PositionStatusWidget();
            RestoreLastSpotFilter();

        }
        protected override void WndProc(ref Message m)
        {
            // Data exchange with the status window is internal (events/methods);
            // WM_COPYDATA is no longer required.
            base.WndProc(ref m);
        }
        private void SendFrequencyToWidget(double freqMHz)
        {
            // Same process: a direct method call instead of WM_COPYDATA to a second window.
            if (statusWidget != null && !statusWidget.IsDisposed)
            {
                statusWidget.ShowSpotFrequency(freqMHz);
            }
        }
        private void ApplyBandFilter(string filterString)
        {
            if (string.IsNullOrWhiteSpace(filterString)) return;

            string[] parts = filterString.Split('|');
            lastFilterMode = parts[0].Trim().ToUpperInvariant();

            lastFilterBands.Clear();

            if (parts.Length > 1)
            {
                if (double.TryParse(parts[1],
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out double f))
                {
                    lastFilterFreq = f;
                }
                else if (lastFilterMode == "LIST")
                {
                    lastFilterBands = parts[1].Split(',').Select(b => b.Trim()).ToList();
                }
            }

            UpdateFilteredSpots();
            this.Invalidate();
            lastSpotFilterString = filterString;   // NEW
            SaveConfigToIni();                     // NEW: save on every change

        }
        

        // ====================== Checks whether a spot matches the current filter ======================
        private bool SpotMatchesFilter(DXSpot spot)
        {
            if (lastFilterMode == "ALL") return true;
            if (lastFilterMode == "NONE") return false;

            string spotBand = GetBandFromFrequency(spot.FrequencyMHz);

            switch (lastFilterMode.ToUpperInvariant())
            {
                case "BAND":
                    return spotBand == GetBandFromFrequency(lastFilterFreq);

                case "BAND±1":
                    return IsWithinBandRange(GetBandFromFrequency(lastFilterFreq), spotBand, 1);

                case "BAND±2":
                    return IsWithinBandRange(GetBandFromFrequency(lastFilterFreq), spotBand, 2);

                case "LIST":
                    return lastFilterBands.Contains(spotBand);

                default:
                    return true;
            }
        }

        private List<DXSpot> FilterSpots(string mode, double freqMHz, List<string> bands)
        {
            List<DXSpot> filtered = new List<DXSpot>();
            string currentBand = GetBandFromFrequency(freqMHz);

            foreach (var spot in dxSpots.ToList())
            {
                string spotBand = GetBandFromFrequency(spot.FrequencyMHz);
                bool accepted = false;

                switch (mode.ToUpperInvariant())
                {
                    case "BAND": accepted = (spotBand == currentBand); break;
                    case "BAND±1": accepted = IsWithinBandRange(currentBand, spotBand, 1); break;
                    case "BAND±2": accepted = IsWithinBandRange(currentBand, spotBand, 2); break;
                    case "ALL": accepted = true; break;
                    case "NONE": accepted = false; break;
                    case "LIST": accepted = bands.Contains(spotBand); break;
                }

                if (accepted) filtered.Add(spot);
            }

            return filtered; // only return it, do not display it
        }




        // Checks whether a spot lies in a neighbouring band (±1 or ±2)
        private bool IsWithinBandRange(string currentBand, string spotBand, int range)
        {
            int currentIndex = Array.FindIndex(Bands, b => b.Name == currentBand);
            int spotIndex = Array.FindIndex(Bands, b => b.Name == spotBand);

            if (currentIndex == -1 || spotIndex == -1) return false;

            return Math.Abs(currentIndex - spotIndex) <= range;
        }

        private void UpdateSpotDisplay(List<DXSpot> spots)
        {
            if (spots == null) return;

            // We filter and convert the list into a finished array BEFORE taking the lock.
            // This relieves the lock a lot and prevents race conditions on AddRange.
            var filteredArray = spots
                .Where(s => s != null && SpotMatchesFilter(s))
                .ToArray();

            lock (dxSpots)
            {
                dxSpots.Clear();
                dxSpots.AddRange(filteredArray);
            }

            // Make sure the redraw is triggered on the UI thread
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action(() => this.Invalidate()));
            }
            else
            {
                this.Invalidate();
            }
        }



        // Determines the band from the frequency
        private string GetBandFromFrequency(double freqMHz)
        {
            if (freqMHz <= 0) return "Unknown";

            foreach (var band in Bands)
            {
                if (freqMHz >= band.Start && freqMHz <= band.End)
                    return band.Name;
            }
            return "Unknown";
        }


        private void SaveBandFilterToIni(string mode, string freqStr, List<string> bands)
        {
            string value = mode;
            if (!string.IsNullOrEmpty(freqStr) && mode.StartsWith("BAND"))
                value += "|" + freqStr;
            if (bands.Count > 0 && mode == "LIST")
                value += "|" + string.Join(",", bands);

            ConfigIni.WriteValue("Filter", "BandFilter", value);
        }
        private void StartAndSyncStatusWidget()
        {
            if (statusWidget != null && !statusWidget.IsDisposed)
            {
                statusWidget.BringToFront();
                PositionStatusWidget();
                return;
            }

            try
            {
                statusWidget = new Widget.StatusWidgetForm();
                statusWidget.SpotFilterChanged += ApplyBandFilter;
                statusWidget.StartPosition = FormStartPosition.Manual;
                statusWidget.Show(this);          // now belongs to this window
                PositionStatusWidget();
                statusWidget.ApplySpotFilter(lastSpotFilterString);
                SendeHardwareSetupAnWidget();
            }
            catch (Exception ex)
            {
                statusWidget = null;
                MessageBox.Show("Statusfenster konnte nicht gestartet werden: " + ex.Message);
            }
        }


        // Keeps the status window below the main window (replaces the former
        // window search by title in the second process).
        private void PositionStatusWidget()
        {
            if (statusWidget == null || statusWidget.IsDisposed) return;

            Rectangle main = this.Bounds;
            statusWidget.Width = main.Width;
            statusWidget.Location = new Point(main.Left, main.Bottom);
        }
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (statusWidget != null && !statusWidget.IsDisposed)
            {
                try
                {
                    statusWidget.Close();
                    statusWidget.Dispose();
                }
                catch
                {
                }
                statusWidget = null;
            }

           
            base.OnFormClosed(e);
        }
      

        public void SendeHardwareSetupAnWidget()
        {
            // Directly in the same process - no window handle, no WM_COPYDATA any more.
            if (statusWidget != null && !statusWidget.IsDisposed)
            {
                statusWidget.ApplyHardwareSettings(activeWinKeyerPort, activeSoundCardId);
            }
        }
        private void LoadConfig()
        {
            string path = ProgramFile("config.ini");
            if (!File.Exists(path))
            {
                currentLanguage = "de";
                return;
            }

            // Set default values in case the keys are still missing in the INI file
            useSpotCollector = false;
            spotCollectorHost = "localhost";
            spotCollectorPort = 8888;

            string[] lines = File.ReadAllLines(path);
            foreach (string line in lines)
            {
                if (!line.Contains("=")) continue;
                string[] parts = line.Split(new[] { '=' }, 2);
                string key = parts[0].Trim();
                string val = parts[1].Trim();

                switch (key)
                {
                    case "Language":
                        val = val.ToLowerInvariant();
                        currentLanguage = (val == "en" || val == "es") ? val : "de";
                        break;
                    case "Callsign": myCall = val; break;
                    case "Locator": homeLocator = val; break;
                    case "PcClockMode": pcClockMode = SunCalculator.NormalizeClockMode(val); break;
                    case "DXCC_CSV": dxccPath = val; break;

                    // Images
                    case "DayImage": dayPath = val; break;
                    case "NightImage": nightPath = val; break;

                    // Rotor
                    case "Port": comPortName = val; break;
                    case "BaudRate": int.TryParse(val, out comBaudRate); break;
                    case "QueryCommand": cmdQuery = val.Replace("\\r", "\r"); break;
                    case "MoveCommand": cmdMove = val.Replace("\\r", "\r"); break;

                    // UDP:
                    case "UDPEnabled":
                        udpEnabled = val == "1";
                        break;

                    case "UDPPort":
                        int.TryParse(val, out udpPort);
                        break;

                    case "UDPTargetIP":
                        udpTargetIp = val;
                        break;

                    // DX cluster
                    case "DXClusterHost":
                        dxClusterHost = val;
                        break;

                    case "DXClusterPort":
                        int.TryParse(val, out dxClusterPort);
                        break;

                    case "DXClusterLogin":
                        dxClusterLogin = val.Replace("\\r", "\r");
                        break;

                    case "MaxDXSpots":
                        int.TryParse(val, out maxDxSpots);

                        // Safety limit
                        if (maxDxSpots < 1)
                            maxDxSpots = 10;

                        if (maxDxSpots > 50)
                            maxDxSpots = 50;

                        break;

                    case "WinKeyerPort":
                        activeWinKeyerPort = val;
                        break;
                    case "SoundCardID":
                        int.TryParse(val, out activeSoundCardId);
                        break;

                    // PTT control
                    case "PttMode":
                        val = val.ToUpperInvariant();
                        activePttMode = (val == "COM" || val == "RIGCTL" || val == "COMMANDER")
                            ? val
                            : "VOX";
                        break;
                    case "PttPort":
                        activePttPort = val;
                        break;
                    case "PttLine":
                        activePttLine = string.Equals(val, "DTR", StringComparison.OrdinalIgnoreCase) ? "DTR" : "RTS";
                        break;
                    case "PttInverted":
                        activePttInverted = (val == "1");
                        break;
                    case "PttHost":
                        if (!string.IsNullOrWhiteSpace(val)) activePttHost = val;
                        break;
                    case "PttRigctlPort":
                        if (int.TryParse(val, out int parsedPttPort) && parsedPttPort > 0 && parsedPttPort <= 65535)
                        {
                            activePttRigctlPort = parsedPttPort;
                        }
                        break;

                    // CAT control
                    case "CatMode":
                        activeCatMode = string.Equals(val, "RIGCTL", StringComparison.OrdinalIgnoreCase)
                            ? "RIGCTL"
                            : "AUTO";
                        break;
                    case "CatHost":
                        if (!string.IsNullOrWhiteSpace(val)) activeCatHost = val;
                        break;
                    case "CatRigctlPort":
                        if (int.TryParse(val, out int parsedCatPort) && parsedCatPort > 0 && parsedCatPort <= 65535)
                        {
                            activeCatRigctlPort = parsedCatPort;
                        }
                        break;
                    case "SpotFilter":
                        lastSpotFilterString = val;
                        break;

                    case "SpotCollectorEnabled":
                        useSpotCollector = (val == "1");
                        break;

                    case "SpotCollectorHost":
                        if (!string.IsNullOrEmpty(val)) spotCollectorHost = val;
                        break;

                    case "SpotCollectorPort":
                        if (int.TryParse(val, out int parsedPort) && parsedPort > 0)
                        {
                            spotCollectorPort = parsedPort;
                        }
                        break;
                }
            }
        }
        private void Form1_Load(object sender, EventArgs e)
        {
            // Can stay empty, or call UpdateGlobalMap()
        }

        
        private void LoadImages()
        {
            try
            {
                // Uses dayPath and nightPath from the INI file - relative paths
                // are resolved in the program directory
                using (Bitmap d = new Bitmap(ProgramFile(dayPath)))
                using (Bitmap n = new Bitmap(ProgramFile(nightPath)))
                {
                    imgDay = new Bitmap(d, 1024, 512);
                    imgNight = new Bitmap(n, 1024, 512);
                }
            }
            catch
            {
                imgDay = new Bitmap(1024, 512);
                imgNight = new Bitmap(1024, 512);
                using (Graphics g = Graphics.FromImage(imgDay)) g.Clear(Color.RoyalBlue);
            }
        }
        private void Form1_MouseClick(object sender, MouseEventArgs e)
        {
            if (gearBtnRect.Contains(e.Location))
            {
                ShowSettingsDialog();
                return;
            }

            if (e.Button == MouseButtons.Right)
            {
                if (hoveredSpots.Count > 0)
                {
                    ShowSpotContextMenu(hoveredSpots);
                }
                else
                {
                    mapContextMenu.Show(this, e.Location);
                }
            }
        }
        private void ShowSpotContextMenu(List<DXSpot> spots)
        {
            ContextMenuStrip menu = new ContextMenuStrip();

            foreach (var spot in spots)
            {
                string band = GetBandFromFrequency(spot.FrequencyMHz);
                string baseText = $"{spot.Call}  {spot.FrequencyMHz:F3} MHz  {band}";

                // Short path entry (turns the rotor to SP and sets the frequency)
                ToolStripMenuItem spItem = new ToolStripMenuItem(baseText + "  → " + T("ShortPath"));
                spItem.Click += (s, e) => ExecuteSpotAction(spot, isShortPath: true, changeFrequency: true, turnRotor: true);

                // Long path entry (turns the rotor to LP and sets the frequency)
                ToolStripMenuItem lpItem = new ToolStripMenuItem(baseText + "  → " + T("LongPath"));
                lpItem.Click += (s, e) => ExecuteSpotAction(spot, isShortPath: false, changeFrequency: true, turnRotor: true);

                // Change the frequency only (the rotor stays where it is)
                ToolStripMenuItem freqOnlyItem = new ToolStripMenuItem(baseText + "  → " + T("OnlyQsy"));
                freqOnlyItem.Click += (s, e) => ExecuteSpotAction(spot, isShortPath: true, changeFrequency: true, turnRotor: false);

                menu.Items.Add(spItem);
                menu.Items.Add(lpItem);
                menu.Items.Add(freqOnlyItem); // Add the new entry
                menu.Items.Add(new ToolStripSeparator());
            }

            // Remove the last separator
            if (menu.Items.Count > 0 && menu.Items[menu.Items.Count - 1] is ToolStripSeparator)
                menu.Items.RemoveAt(menu.Items.Count - 1);

            menu.Show(this, mousePos);
        }
        

        private void ExecuteSpotAction(DXSpot spot, bool isShortPath, bool changeFrequency, bool turnRotor)
        {
            if (spot == null) return;

            // Only turn the rotor when requested
            if (turnRotor)
            {
                double bearing = isShortPath ? currentBearingSP : currentBearingLP;
                StartRotor(bearing);
            }

            // Send the frequency to the widget
            if (changeFrequency && spot.FrequencyMHz > 0)
            {
                SendFrequencyToWidget(spot.FrequencyMHz);
            }

            // For logging and debugging purposes:
            string pathType = turnRotor ? (isShortPath ? "Short Path" : "Long Path") : "Keine Drehung";
            string freqInfo = changeFrequency ? $" + Freq {spot.FrequencyMHz:F3}" : "";

        }

   


        private void Form1_MouseMove(object sender, MouseEventArgs e)
        {
            mousePos = e.Location;

            // 1. Calculate the coordinates of the home station (locator) and of the mouse position
            var (latH, lonH) = LocatorToCoords(homeLocator);
            var (latM, lonM) = PixelToLatLon(mousePos.X, mousePos.Y, this.ClientSize.Width, this.ClientSize.Height);

            // 2. Calculate the bearings (short path / long path) and the distances
            currentBearingSP = CalculateBearing(latH, lonH, latM, lonM);
            currentBearingLP = (currentBearingSP + 180) % 360;
            distSP = CalculateDistance(latH, lonH, latM, lonM);
            distLP = (2 * Math.PI * 6371.0) - distSP; // Earth circumference minus short path

            // 3. Determine the DXCC entity below the mouse (nearest prefix from the CSV)
            if (dxccList.Count > 0)
            {
                double minDistance = double.MaxValue;
                DXCCData found = null;

                foreach (var land in dxccList)
                {
                    double d = CalculateDistance(latM, lonM, land.Lat, land.Lon);
                    if (d < minDistance)
                    {
                        minDistance = d;
                        found = land;
                    }
                }

                // If the pointer is close enough to the country (below 1500 km) we pick it
                if (found != null && minDistance < 1500)
                {
                    selectedDXCC = found;
                    string displayName = found.Name.Split('(')[0].Trim();
                    currentLandInfo = $"{found.Prefix} - {displayName}";
                }
                else
                {
                    selectedDXCC = null;
                    currentLandInfo = T("HighSeas");
                }
            }

            // 4. MULTI SPOT DETECTION: collect all spots at the current mouse position
            hoveredSpots.Clear();
            lock (dxSpots)
            {
                foreach (DXSpot spot in dxSpots)
                {
                    // Calculate the pixel position of the red square on the map
                    Point p = LatLonToPixel(spot.Lat, spot.Lon, this.ClientSize.Width, this.ClientSize.Height);

                    // Create a tolerance area (hit box) of 6x6 pixels around that point
                    Rectangle r = new Rectangle(p.X - 6, p.Y - 6, 12, 12);

                    // If the mouse is inside this square, add the spot to the list
                    if (r.Contains(mousePos))
                    {
                        hoveredSpots.Add(spot);
                    }
                }
            }

            // 5. Redraw the form (triggers OnPaint to draw the lines and the new tooltip)
            this.Invalidate();
        }


        private void Form1_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && hoveredSpots.Count > 0)
            {
                // Left double click = turn short path only
                ExecuteSpotAction(hoveredSpots[0], isShortPath: true, changeFrequency: false, turnRotor: true);
            }
            else if (e.Button == MouseButtons.Left)
            {
                // Normal behaviour outside of spots
                StartRotor(currentBearingSP);
            }
        }

        private void StartRotor(double angle)
        {
            if (rotorPort != null && rotorPort.IsOpen)
            {
                targetHeading = angle % 360;
                isRotating = true;
                rotorUpdateTimer.Interval = 1000;
                // Uses the move command from the INI file
                string cmd = string.Format(cmdMove, (int)targetHeading);
                rotorPort.Write(cmd);
            }
        }
       

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int w = this.ClientSize.Width;
            int h = this.ClientSize.Height;

            // 1. Draw the background
            if (imgBackground != null) g.DrawImageUnscaled(imgBackground, 0, 0);

            // 2. Retrieve the coordinates only ONCE
            var (latH, lonH) = LocatorToCoords(homeLocator);
            var (latM, lonM) = PixelToLatLon(mousePos.X, mousePos.Y, w, h);

            // --- ROTOR VECTOR (1000 km) ---
            // We use latH/lonH declared further above
            var rotorTarget = GetPointByDistAndHeading(latH, lonH, 1000, actualRotorHeading);

            using (var rotorPen = new Pen(Color.OrangeRed, 3))
            {
                // Arrow head (namespace stated explicitly in case Drawing2D is not imported)
                rotorPen.CustomEndCap = new System.Drawing.Drawing2D.AdjustableArrowCap(4, 4);

                // Draw the line from home to the calculated rotor target
                // Use .Item1 and .Item2 for the lat/lon of the target
                DrawGreatCircle(g, latH, lonH, rotorTarget.Item1, rotorTarget.Item2, Color.OrangeRed, 3, true, w, h);
            }

            // 3. Great circle lines (mouse target)
            DrawGreatCircle(g, latH, lonH, latM, lonM, Color.Orange, 3, true, w, h);
            DrawGreatCircle(g, latH, lonH, latM, lonM, Color.FromArgb(120, Color.White), 1, false, w, h);

            // 4. Home marker
            Point homePx = LatLonToPixel(latH, lonH, w, h);
            g.FillEllipse(Brushes.Red, homePx.X - 5, homePx.Y - 5, 10, 10);
            g.DrawEllipse(Pens.White, homePx.X - 5, homePx.Y - 5, 10, 10);

            // 5. UI elements
            DrawUI(g);
            DrawDigitalClockAndRotor(g);

            // 5a. DX cluster
            DrawDxSpots(g);

            // 6. Prefix at the mouse pointer
            if (selectedDXCC != null)
            {
                using (Font tooltipFont = new Font("Consolas", 10, FontStyle.Bold))
                {
                    string prefix = new string(selectedDXCC.Prefix.Where(c => !char.IsControl(c) && !char.IsWhiteSpace(c)).ToArray());
                    Size textSize = TextRenderer.MeasureText(prefix, tooltipFont);

                    int tx = mousePos.X + 15;
                    int ty = mousePos.Y - 20;

                    using (SolidBrush tipBg = new SolidBrush(Color.FromArgb(180, 0, 0, 0)))
                    {
                        g.FillRectangle(tipBg, tx - 2, ty - 2, textSize.Width + 4, textSize.Height + 2);
                    }
                    g.DrawRectangle(Pens.Orange, tx - 2, ty - 2, textSize.Width + 4, textSize.Height + 2);
                    g.DrawString(prefix, tooltipFont, Brushes.Yellow, tx, ty);
                }
                // --- Draw the multi tooltip for DX spots ---
                if (hoveredSpots.Count > 0)
                {
                    Font tf = new Font("Consolas", 9);

                    // Combine all messages with a line break
                    List<string> messages = new List<string>();
                    foreach (var spot in hoveredSpots)
                    {
                        messages.Add(spot.FullMessage);
                    }

                    // Determine the longest line for the width and calculate the total height
                    int maxLineWidth = 0;
                    int totalHeight = 0;
                    int lineHeight = 15; // Approximate height of one line in Consolas 9

                    foreach (string msg in messages)
                    {
                        Size sz = TextRenderer.MeasureText(msg, tf);
                        if (sz.Width > maxLineWidth) maxLineWidth = sz.Width;
                        totalHeight += lineHeight;
                    }

                    int tooltipWidth = maxLineWidth + 12;
                    int tooltipHeight = totalHeight + 10;

                    int tx = mousePos.X + 15;
                    int ty = mousePos.Y + 15;

                    // Screen edge protection (so the tooltip does not leave the window)
                    if (tx + tooltipWidth > this.ClientSize.Width) tx = mousePos.X - tooltipWidth - 15;
                    if (ty + tooltipHeight > this.ClientSize.Height) ty = mousePos.Y - tooltipHeight - 15;

                    if (tx < 0) tx = 0;
                    if (ty < 0) ty = 0;

                    // Draw the background box (slightly transparent black)
                    using (SolidBrush bg = new SolidBrush(Color.FromArgb(230, 0, 0, 0)))
                    {
                        g.FillRectangle(bg, tx, ty, tooltipWidth, tooltipHeight);
                    }
                    g.DrawRectangle(Pens.Yellow, tx, ty, tooltipWidth, tooltipHeight);

                    // Write all messages one below the other, line by line
                    int currentY = ty + 5;
                    foreach (string msg in messages)
                    {
                        g.DrawString(msg, tf, Brushes.Yellow, tx + 6, currentY);
                        currentY += lineHeight;
                    }
                }
                
            }
            

        }

        private void DrawUI(Graphics g)
        {
            // 1. Dimensions: height clearly reduced
            int boxWidth = 280;
            int boxHeight = 115; // More compact
            int margin = 20;
            int footerY = this.ClientSize.Height - boxHeight - margin;

            // 2. Background and border (same style as on the right)
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(170, 0, 0, 0)))
                g.FillRectangle(bg, 15, footerY, boxWidth, boxHeight);

            g.DrawRectangle(new Pen(Color.FromArgb(100, 255, 255, 255), 1), 15, footerY, boxWidth, boxHeight);

            if (selectedDXCC != null)
            {
                Font headerFont = new Font("Consolas", 13, FontStyle.Bold);
                Font labelFont = new Font("Arial", 8, FontStyle.Bold);
                Font dataFont = new Font("Consolas", 10, FontStyle.Bold);

                string displayName = selectedDXCC.Name.Split('(')[0].Trim();
                if (displayName.Length > 22) displayName = displayName.Substring(0, 19) + "...";

                // --- DX ENTITY ---
                g.DrawString(T("DxEntity"), labelFont, Brushes.Black, 26, footerY + 9);
                g.DrawString(T("DxEntity"), labelFont, Brushes.Yellow, 25, footerY + 8);
                g.DrawString($"{selectedDXCC.Prefix} - {displayName}", headerFont, Brushes.White, 25, footerY + 20);

                // --- Geo information ---
                string geoInfo = $"Region: {selectedDXCC.Cont} | CQ: {selectedDXCC.CQ} | ITU: {selectedDXCC.ITU}";
                g.DrawString(geoInfo, dataFont, Brushes.Cyan, 25, footerY + 45);

                // Separator line (moved up a bit)
                g.DrawLine(new Pen(Color.FromArgb(80, 255, 255, 255)), 25, footerY + 65, boxWidth + 5, footerY + 65);

                // --- Path information ---
                g.DrawString($"SP: {currentBearingSP:0.0}° | {distSP:0} km", dataFont, Brushes.Orange, 25, footerY + 73);

                string lpText = $"LP: {currentBearingLP:0.0}° | {distLP:0} km";
                using (SolidBrush lpBrush = new SolidBrush(Color.FromArgb(200, 220, 255)))
                {
                    g.DrawString(lpText, dataFont, Brushes.Black, 26, footerY + 93); // Shadow
                    g.DrawString(lpText, dataFont, lpBrush, 25, footerY + 92);
                }
            }
        }
        private void RestoreLastSpotFilter()
        {
            if (string.IsNullOrWhiteSpace(lastSpotFilterString))
            {
                return;
            }


            ApplyBandFilter(lastSpotFilterString);

            // The status window receives the filter when it starts
            // (see StartAndSyncStatusWidget) - no waiting for a foreign window any more.
        }
        private void SendFilterToWidget(string filterString)
        {
            // Same process: the filter is passed directly.
            if (statusWidget != null && !statusWidget.IsDisposed)
            {
                statusWidget.ApplySpotFilter(filterString);
            }
        }
        private void LoadDXCCFromCSV(string filePath)
        {
            try
            {
                // Resolve relative paths (e.g. "Entidades DXCC.CSV") in the program directory
                filePath = ProgramFile(filePath);

                if (!System.IO.File.Exists(filePath)) return;

                var lines = System.IO.File.ReadAllLines(filePath);
                dxccList.Clear();

                foreach (var line in lines)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;

                    // 1. Split the line
                    var p = line.Split(',');

                    // Every field is enclosed in quotes, so they have to be cleaned
                    // Build a list of cleaned strings
                    List<string> cleanParts = new List<string>();
                    foreach (string s in p)
                    {
                        // Removes all " characters and trims whitespace
                        cleanParts.Add(s.Replace("\"", "").Trim());
                    }

                   
                    if (cleanParts.Count >= 8)
                    {
                        try
                        {
                            double lat = double.Parse(cleanParts[6], System.Globalization.CultureInfo.InvariantCulture);
                            double lon = double.Parse(cleanParts[7], System.Globalization.CultureInfo.InvariantCulture);

                            dxccList.Add(new DXCCData
                            {
                                Prefix = cleanParts[0].Trim(),
                                Name = cleanParts[1],
                                CQ = cleanParts[3],
                                ITU = cleanParts[4],
                                Cont = cleanParts[5],
                                Lat = lat,
                                Lon = lon
                            });
                        }
                        catch { continue; } // Skip the header or broken lines
                    }
                }
                this.Text = $"DX Rotator Control {myCall}";
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("CsvError") + ": " + ex.Message);
            }
        }

        // --- Helper methods (coordinates and math) ---

       
        protected override void OnResizeEnd(EventArgs e)
        {
            base.OnResize(e);


            UpdateGlobalMap();
            Invalidate();
        }
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);

            if (WindowState == FormWindowState.Maximized)
            {
                UpdateGlobalMap();
                Invalidate();
            }
        }
        // True UTC regardless of how the user configured the PC clock:
        // "auto" uses the Windows clock together with the Windows time zone (correct for
        // every consistent Windows setup, whether the clock shows local time or UTC),
        // "utc" takes the displayed clock value as UTC (clock set to UTC manually).
        private DateTime GetUtcNow()
        {
            return SunCalculator.ResolveUtcNow(pcClockMode, DateTime.UtcNow, DateTime.Now);
        }

        private void UpdateGlobalMap()
        {
           

            int w = this.ClientSize.Width;
            int h = this.ClientSize.Height;

           // Width or height is 0 (e.g. with a minimized window)
            if (w <= 0 || h <= 0) return;

            if (imgDay == null || imgNight == null) return;

            
            // Clean up the old instance before assigning the variable again
            if (imgBackground != null)
            {
                imgBackground.Dispose();
            }

            imgBackground = new Bitmap(w, h);

            // The day/night side is calculated from true UTC and the geographic coordinates only.
            // Neither the Windows time zone nor the local time at the entered locator is an input:
            // the locator only centres the map (lonOffset, used in the longitude calculation below).
            DateTime now = GetUtcNow();

            // Position of the sun (declination and subsolar longitude) including the equation
            // of time; accurate to well below one minute for any locator.
            double declRad, sunLonRad;
            SunCalculator.GetSunPosition(now, out declRad, out sunLonRad);

            double sinDecl = Math.Sin(declRad);
            double cosDecl = Math.Cos(declRad);
            const double Deg = Math.PI / 180.0;

            // We use the original images because the shift is already contained in the longitude.
            for (int y = 0; y < h; y++)
            {
                // Latitude is constant for the whole row (same formula as PixelToLatLon)
                double lat = 90.0 - (double)y / h * 180.0;
                double latR = lat * Deg;
                double sinLatDecl = Math.Sin(latR) * sinDecl;
                double cosLatDecl = Math.Cos(latR) * cosDecl;

                for (int x = 0; x < w; x++)
                {
                    // Geographic longitude; includes lonOffset so the map is centred on the locator
                    double lon = ((double)x / w * 360.0 - 180.0 + lonOffset + 540.0) % 360.0 - 180.0;
                    double lonR = lon * Deg;

                    // Cosine of the solar zenith angle; > 0 means the sun is above the horizon
                    double cosZ = sinLatDecl + cosLatDecl * Math.Cos(lonR - sunLonRad);

                    // Pick pixels from the original images (without calling ShiftImage)
                    // Here we must use LatLonToPixel WITHOUT offset to find the source pixel
                    Point srcPx = LatLonToPixel_Raw(lat, lon, imgDay.Width, imgDay.Height);
                    Color c = (cosZ > 0) ? imgDay.GetPixel(srcPx.X, srcPx.Y) : imgNight.GetPixel(srcPx.X, srcPx.Y);

                    // Colour the twilight (terminator) yellow: zenith angle 84°..96° around 90°
                    // (cos 96° = -0.104528, cos 84° = +0.104528) -> only compute Acos inside the band
                    if (Math.Abs(cosZ) < 0.104528)
                    {
                        double zenith = Math.Acos(Math.Max(-1, Math.Min(1, cosZ))) * 180 / Math.PI;
                        c = BlendWithYellow(c, (1 - Math.Abs(zenith - 90) / 6.0) * 0.3);
                    }

                    imgBackground.SetPixel(x, y, c);
                }
            }
        }

        private Bitmap ShiftImage(Bitmap src, double lHome)
        {
            Bitmap res = new Bitmap(src.Width, src.Height);
            using (Graphics g = Graphics.FromImage(res))
            {
                int shift = (int)(src.Width / 2.0 - (lHome + 180.0) * (src.Width / 360.0));
                g.DrawImage(src, shift, 0);
                g.DrawImage(src, shift + (shift > 0 ? -src.Width : src.Width), 0);
            }
            return res;
        }

        private (double lat, double lon) LocatorToCoords(string loc)
        {
            // Fallback for a wrong locator
            if (!IsValidLocator(loc))
                return (18.4861, -69.8923); // Fallback to Santiago/Santo Domingo

            loc = loc.Trim().ToUpperInvariant();

            // South-west corner of the 6-character subsquare (5' longitude x 2.5' latitude)
            double ln = (loc[0] - 'A') * 20 - 180 + (loc[2] - '0') * 2 + (loc[4] - 'A') / 12.0;
            double lt = (loc[1] - 'A') * 10 - 90 + (loc[3] - '0') + (loc[5] - 'A') / 24.0;

            if (loc.Length == 6)
            {
                // Centre of the subsquare
                ln += 1.0 / 24.0;
                lt += 1.0 / 48.0;
            }
            else if (loc.Length == 8)
            {
                // Characters 7 and 8: 10 x 10 subdivision of the subsquare
                // (longitude step 0.5', latitude step 0.25'), centre of the cell
                ln += (loc[6] - '0') / 120.0 + 1.0 / 240.0;
                lt += (loc[7] - '0') / 240.0 + 1.0 / 480.0;
            }
            else
            {
                // Characters 9 and 10: 24 x 24 subdivision of that cell
                // (longitude step 0.5'/24, latitude step 0.25'/24), centre of the cell
                ln += (loc[6] - '0') / 120.0 + (loc[8] - 'A') / 2880.0 + 1.0 / 5760.0;
                lt += (loc[7] - '0') / 240.0 + (loc[9] - 'A') / 5760.0 + 1.0 / 11520.0;
            }

            return (lt, ln);
        }

        private (double lat, double lon) PixelToLatLon(int x, int y, int w, int h)
        {
            double lon = ((double)x / w * 360 - 180 + lonOffset + 540) % 360 - 180;
            double lat = 90 - (double)y / h * 180;
            return (lat, lon);
        }

        private Point LatLonToPixel(double lat, double lon, int w, int h)
        {
            int x = (int)(((lon - lonOffset + 540) % 360 - 180 + 180) * w / 360);
            int y = (int)((90 - lat) * h / 180);
            return new Point(x, y);
        }

        private double CalculateDistance(double lt1, double ln1, double lt2, double ln2)
        {
            double r1 = lt1 * Math.PI / 180, r2 = lt2 * Math.PI / 180, dLt = r2 - r1, dLn = (ln2 - ln1) * Math.PI / 180;
            double a = Math.Sin(dLt / 2) * Math.Sin(dLt / 2) + Math.Cos(r1) * Math.Cos(r2) * Math.Sin(dLn / 2) * Math.Sin(dLn / 2);
            return 6371 * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        }

        private double CalculateBearing(double lt1, double ln1, double lt2, double ln2)
        {
            double dLn = (ln2 - ln1) * Math.PI / 180, y = Math.Sin(dLn) * Math.Cos(lt2 * Math.PI / 180), x = Math.Cos(lt1 * Math.PI / 180) * Math.Sin(lt2 * Math.PI / 180) - Math.Sin(lt1 * Math.PI / 180) * Math.Cos(lt2 * Math.PI / 180) * Math.Cos(dLn);
            return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
        }

        private void DrawGreatCircle(Graphics g, double lat1, double lon1, double lat2, double lon2, Color c, float thickness, bool sp, int w, int h)
        {
            double d = CalculateDistance(lat1, lon1, lat2, lon2) / 6371.0;
            if (d < 0.01) return;
            Point? last = null;
            using (Pen p = new Pen(c, thickness))
            {
                for (int i = 0; i <= 100; i++)
                {
                    double f = (double)i / 100;
                    if (!sp) f = -f * (2 * Math.PI - d) / d;
                    var res = GetIntermediate(lat1, lon1, lat2, lon2, f);
                    Point curr = LatLonToPixel(res.Item1, res.Item2, w, h);
                    if (last.HasValue && Math.Abs(curr.X - last.Value.X) < w / 2) g.DrawLine(p, last.Value, curr);
                    last = curr;
                }
            }
        }

        private void DrawDigitalClockAndRotor(Graphics g)
        {
            int w = this.ClientSize.Width;
            int h = this.ClientSize.Height;

            // We fit the width exactly to the Consolas font (approx. 165 pixels)
            int boxWidth = 165;
            int boxHeight = 110;
            int margin = 20;

            // Calculate X so that the box is flush with the margin on the right
            int rectX = w - boxWidth - margin;
            int rectY = h - boxHeight - margin;

            // 1. Background (a bit darker for contrast)
            using (SolidBrush bgBrush = new SolidBrush(Color.FromArgb(170, 0, 0, 0)))
            {
                g.FillRectangle(bgBrush, rectX, rectY, boxWidth, boxHeight);
            }

            // Border
            g.DrawRectangle(new Pen(Color.FromArgb(100, 255, 255, 255), 1), rectX, rectY, boxWidth, boxHeight);

            // 2. Fonts
            Font digitFont = new Font("Consolas", 22, FontStyle.Bold);
            Font labelFont = new Font("Arial", 8, FontStyle.Bold);

            // 3. Time logic

            // Time logic with blinking colons

            // Time logic with fixed colons (true UTC, see GetUtcNow)
            string timeStr = GetUtcNow().ToString("HH:mm:ss");

            // 4. Drawing - everything horizontally centred or flush

            // --- UTC BLOCK ---
            // Label (shadow + yellow)
            g.DrawString(T("UtcTime"), labelFont, Brushes.Black, rectX + 11, rectY + 9);
            g.DrawString(T("UtcTime"), labelFont, Brushes.Yellow, rectX + 10, rectY + 8);

            // The time (indented slightly for optical centring)
            g.DrawString(timeStr, digitFont, Brushes.LimeGreen, rectX + 8, rectY + 20);

            // Separator line (symmetric across almost the full width)
            g.DrawLine(new Pen(Color.FromArgb(80, 255, 255, 255)), rectX + 8, rectY + 58, rectX + boxWidth - 8, rectY + 58);

            // --- ROTOR BLOCK ---
            // Label (shadow + yellow)
            g.DrawString(T("RotorBearing"), labelFont, Brushes.Black, rectX + 11, rectY + 63);
            g.DrawString(T("RotorBearing"), labelFont, Brushes.Yellow, rectX + 10, rectY + 62);

            // Rotor value
            g.DrawString($"{actualRotorHeading:000}°", digitFont, Brushes.OrangeRed, rectX + 8, rectY + 75);

            // --- GEAR BUTTON AT THE BOTTOM RIGHT OF THE BOX ---
            // We use Segoe UI Symbol for the real Windows gear
            using (Font iconFont = new Font("Segoe UI Symbol", 12))
            {
                // Position: bottom right inside the box (rectX + boxWidth - margin)
                // The gear symbol is \u2699
                string gearSymbol = "\u2699";

                // Button area for click detection (important for MouseClick!)
                gearBtnRect = new Rectangle(rectX + boxWidth - 25, rectY + boxHeight - 25, 20, 20);

                // Draw it (slightly transparent white/grey)
                g.DrawString(gearSymbol, iconFont, Brushes.Gray, gearBtnRect.X, gearBtnRect.Y);

                // Optional: small hover effect (turns white when the mouse is over it)
                if (gearBtnRect.Contains(mousePos))
                {
                    g.DrawString(gearSymbol, iconFont, Brushes.White, gearBtnRect.X, gearBtnRect.Y);
                }
            }
        }

        private (double, double) GetIntermediate(double lat1, double lon1, double lat2, double lon2, double f)
        {
            double φ1 = lat1 * Math.PI / 180, λ1 = lon1 * Math.PI / 180, φ2 = lat2 * Math.PI / 180, λ2 = lon2 * Math.PI / 180;
            double d = 2 * Math.Asin(Math.Sqrt(Math.Pow(Math.Sin((φ2 - φ1) / 2), 2) + Math.Cos(φ1) * Math.Cos(φ2) * Math.Pow(Math.Sin((λ2 - λ1) / 2), 2)));
            double A = Math.Sin((1 - f) * d) / Math.Sin(d), B = Math.Sin(f * d) / Math.Sin(d);
            double x = A * Math.Cos(φ1) * Math.Cos(λ1) + B * Math.Cos(φ2) * Math.Cos(λ2), y = A * Math.Cos(φ1) * Math.Sin(λ1) + B * Math.Cos(φ2) * Math.Sin(λ2), z = A * Math.Sin(φ1) + B * Math.Sin(φ2);
            return (Math.Atan2(z, Math.Sqrt(x * x + y * y)) * 180 / Math.PI, Math.Atan2(y, x) * 180 / Math.PI);
        }

        private (double lat, double lon) GetPointByDistAndHeading(double lat, double lon, double distKm, double bearing)
        {
            double R = 6371.0; // Earth radius
            double ad = distKm / R;
            double la1 = lat * Math.PI / 180.0;
            double lo1 = lon * Math.PI / 180.0;
            double br = bearing * Math.PI / 180.0;

            double la2 = Math.Asin(Math.Sin(la1) * Math.Cos(ad) + Math.Cos(la1) * Math.Sin(ad) * Math.Cos(br));
            double lo2 = lo1 + Math.Atan2(Math.Sin(br) * Math.Sin(ad) * Math.Cos(la1), Math.Cos(ad) - Math.Sin(la1) * Math.Sin(la2));

            return (la2 * 180.0 / Math.PI, lo2 * 180.0 / Math.PI);
        }

        private Color BlendWithYellow(Color b, double i)
        {
            return Color.FromArgb((int)(b.R + i * (255 - b.R)), (int)(b.G + i * (255 - b.G)), (int)(b.B * (1 - i)));
        }

        // Called from the context menu or by a double click

        private void QueryRotorPosition()
        {
            if (rotorPort == null || !rotorPort.IsOpen) return;
            try
            {
                rotorPort.DiscardInBuffer();
                rotorPort.Write(cmdQuery); // Uses the query command from the INI file

                System.Threading.Thread.Sleep(200);
                string response = rotorPort.ReadExisting();

                if (!string.IsNullOrEmpty(response) && response.Contains("+"))
                {
                    int plusIndex = response.IndexOf('+');
                    if (response.Length >= plusIndex + 5)
                    {
                        string valString = response.Substring(plusIndex + 1, 4);
                        if (double.TryParse(valString, out double val))
                        {
                            if (val > 360) val /= 10.0;
                            actualRotorHeading = val;
                            SendRotorStatus();
                            if (isRotating)
                            {
                                double diff = Math.Abs(actualRotorHeading - targetHeading);
                                if (diff > 180) diff = 360 - diff;
                                if (diff <= 2.0)
                                {
                                    isRotating = false;
                                    rotorUpdateTimer.Interval = 2000;
                                }
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private Point LatLonToPixel_Raw(double lat, double lon, int w, int h)
        {
            // Default projection: -180 = 0, 0 = w/2, 180 = w
            int x = (int)((lon + 180) * (w / 360.0));
            int y = (int)((90 - lat) * (h / 180.0));

            // Bounds check
            x = Math.Max(0, Math.Min(w - 1, x));
            y = Math.Max(0, Math.Min(h - 1, y));
            return new Point(x, y);
        }

        
        private void ShowSettingsDialog()
        {
            Form f = new Form()
            {
                Width = 500,
                Height = 1060,
                Text = T("Configuration"),
                AutoScroll = true,
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                BackColor = Color.WhiteSmoke
            };

            // Temporary variables for editing
            string tempCall = myCall;
            string tempLoc = homeLocator;
            string tempPcClockMode = pcClockMode;
            string tempPort = comPortName;
            string tempCsv = dxccPath;
            string tempDay = dayPath;
            string tempNight = nightPath;
            int tempBaud = comBaudRate;
            string tempQ = cmdQuery;
            string tempM = cmdMove;
            bool tempUdpEnabled = udpEnabled;
            int tempUdpPort = udpPort;
            string tempUdpIp = udpTargetIp;
            string tempDxHost = dxClusterHost;
            int tempDxPort = dxClusterPort;
            string tempDxLogin = dxClusterLogin;
            int tempMaxDxSpots = maxDxSpots;

            // Temporary variables for WinKeyer and sound card
            string tempWkPort = activeWinKeyerPort;
            int tempSoundId = activeSoundCardId;

            // Temporary variables for the PTT control
            string tempPttMode = activePttMode;
            string tempPttPort = activePttPort;
            string tempPttLine = activePttLine;
            bool tempPttInverted = activePttInverted;
            string tempPttHost = activePttHost;
            int tempPttRigctlPort = activePttRigctlPort;

            // Temporary variables for the CAT control
            string tempCatMode = activeCatMode;
            string tempCatHost = activeCatHost;
            int tempCatRigctlPort = activeCatRigctlPort;

            // Temporary variables for SpotCollector
            bool tempUseSc = useSpotCollector;
            string tempScHost = spotCollectorHost;
            int tempScPort = spotCollectorPort;
            string tempLanguage = currentLanguage;

            int y = 20;

            f.Controls.Add(new Label()
            {
                Text = T("Language"),
                Left = 25,
                Top = y + 4,
                Width = 100,
                Height = 20
            });

            ComboBox cbLanguage = new ComboBox()
            {
                Left = 130,
                Top = y,
                Width = 310,
                Height = 26,
                Font = new Font("Segoe UI", 9F),
                DropDownHeight = 80,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            cbLanguage.Items.Add(T("German"));
            cbLanguage.Items.Add(T("English"));
            cbLanguage.Items.Add(T("Spanish"));
            cbLanguage.SelectedIndex = tempLanguage == "en" ? 1 : tempLanguage == "es" ? 2 : 0;
            cbLanguage.SelectedIndexChanged += (s, e) =>
            {
                tempLanguage = cbLanguage.SelectedIndex == 1 ? "en" : cbLanguage.SelectedIndex == 2 ? "es" : "de";
            };
            f.Controls.Add(cbLanguage);
            y += 28;

            AddHeader(f, T("UserLocation"), ref y);
            AddSetting(f, T("Callsign"), tempCall, (val) => tempCall = val, ref y);
            AddSetting(f, T("Locator"), tempLoc, (val) => tempLoc = val, ref y);

            // Time basis of the PC clock for the day/night map and the UTC clock.
            // Needed only when the clock was set to UTC manually without changing the
            // Windows time zone; the normal Windows setup works with "Automatic".
            f.Controls.Add(new Label()
            {
                Text = T("PcClock"),
                Left = 25,
                Top = y + 4,
                Width = 100,
                Height = 20
            });
            ComboBox cbPcClock = new ComboBox()
            {
                Left = 130,
                Top = y,
                Width = 310,
                Height = 22,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            cbPcClock.Items.Add(T("PcClockAuto"));
            cbPcClock.Items.Add(T("PcClockUtc"));
            cbPcClock.SelectedIndex = tempPcClockMode == SunCalculator.ClockUtc ? 1 : 0;
            cbPcClock.SelectedIndexChanged += (s, e) =>
            {
                tempPcClockMode = cbPcClock.SelectedIndex == 1 ? SunCalculator.ClockUtc : SunCalculator.ClockAuto;
            };
            f.Controls.Add(cbPcClock);
            y += 28;

            AddHeader(f, T("RotorInterface"), ref y);

            f.Controls.Add(new Label()
            {
                Text = T("RotorType"),
                Left = 25,
                Top = y,
                Width = 100
            });

            ComboBox cbRotorPreset = new ComboBox()
            {
                Left = 130,
                Top = y,
                Width = 310,
                DropDownStyle = ComboBoxStyle.DropDownList
            };

            cbRotorPreset.Items.Add(T("SelectPreset"));
            foreach (string rotorName in rotorPresets.Keys)
            {
                cbRotorPreset.Items.Add(rotorName);
            }
            cbRotorPreset.SelectedIndex = 0;
            f.Controls.Add(cbRotorPreset);

            y += 25;

            AddComPortSetting(f, T("ComPort"), tempPort, (val) => tempPort = val, ref y, "", 130, 310);
            TextBox tbBaud = AddSetting(f, T("BaudRate"), tempBaud.ToString(), (val) => int.TryParse(val, out tempBaud), ref y);
            TextBox tbQuery = AddSetting(f, T("QueryCommand"), tempQ.Replace("\r", "\\r"), (val) => tempQ = val.Replace("\\r", "\r"), ref y);
            TextBox tbMove = AddSetting(f, T("MoveCommand"), tempM.Replace("\r", "\\r"), (val) => tempM = val.Replace("\\r", "\r"), ref y);

            cbRotorPreset.SelectedIndexChanged += (s, e) =>
            {
                if (cbRotorPreset.SelectedIndex <= 0) return;
                string selected = cbRotorPreset.SelectedItem.ToString();
                if (!rotorPresets.ContainsKey(selected)) return;

                RotorPreset p = rotorPresets[selected];
                tempBaud = p.Baud;
                tempQ = p.QueryCommand.Replace("\\r", "\r");
                tempM = p.MoveCommand.Replace("\\r", "\r");

                tbBaud.Text = tempBaud.ToString();
                tbQuery.Text = p.QueryCommand;
                tbMove.Text = p.MoveCommand;
            };

            AddHeader(f, T("FilePaths"), ref y);
            AddSetting(f, T("DXCCCsv"), tempCsv, (val) => tempCsv = val, ref y, true, "CSV|*.csv");
            AddSetting(f, T("DayImage"), tempDay, (val) => tempDay = val, ref y, true, "Bilder|*.jpg;*.png");
            AddSetting(f, T("NightImage"), tempNight, (val) => tempNight = val, ref y, true, "Bilder|*.jpg;*.png");

            AddHeader(f, T("DXCluster"), ref y);
            AddSetting(f, T("ClusterHost"), tempDxHost, (val) => tempDxHost = val, ref y);
            AddSetting(f, T("ClusterPort"), tempDxPort.ToString(), (val) => int.TryParse(val, out tempDxPort), ref y);
            AddSetting(f, T("LoginCommand"), tempDxLogin.Replace("\r", "\\r"), (val) => tempDxLogin = val.Replace("\\r", "\r"), ref y);
            AddSetting(f, T("MaxSpots"), tempMaxDxSpots.ToString(), (val) =>
            {
                int.TryParse(val, out tempMaxDxSpots);
                if (tempMaxDxSpots < 1) tempMaxDxSpots = 1;
                if (tempMaxDxSpots > 50) tempMaxDxSpots = 50;
            }, ref y);

            AddHeader(f, T("SpotCollector"), ref y);

            CheckBox chkSc = new CheckBox()
            {
                Text = T("SpotCollectorInclude"),
                Left = 130,
                Top = y,
                Width = 250,
                Checked = tempUseSc
            };
            f.Controls.Add(chkSc);
            y += 35;

            // Use AddSetting for host and port
            TextBox tbScHost = AddSetting(f, T("SpotCollectorHost"), tempScHost, (val) => tempScHost = val, ref y);
            TextBox tbScPort = AddSetting(f, T("SpotCollectorPort"), tempScPort.ToString(), (val) => int.TryParse(val, out tempScPort), ref y);

            // Grey out / enable the fields depending on the check box state
            tbScHost.Enabled = tempUseSc;
            tbScPort.Enabled = tempUseSc;

            chkSc.CheckedChanged += (s, e) =>
            {
                tempUseSc = chkSc.Checked;
                tbScHost.Enabled = tempUseSc;
                tbScPort.Enabled = tempUseSc;
            };
            AddHeader(f, T("UdpInterface"), ref y);
            CheckBox chkUdp = new CheckBox()
            {
                Text = T("UdpEnable"),
                Left = 130,
                Top = y,
                Width = 200,
                Checked = tempUdpEnabled
            };
            chkUdp.CheckedChanged += (s, e) => { tempUdpEnabled = chkUdp.Checked; };
            f.Controls.Add(chkUdp);

            y += 35;
            AddSetting(f, T("UdpPort"), tempUdpPort.ToString(), (val) => int.TryParse(val, out tempUdpPort), ref y);
            AddSetting(f, T("UdpTargetIp"), tempUdpIp, (val) => tempUdpIp = val, ref y);

            AddHeader(f, T("KeyerAudio"), ref y);
            AddComPortSetting(f, T("WinKeyerPort"), tempWkPort, (val) => tempWkPort = val, ref y, "NONE", 130, 310);

            f.Controls.Add(new Label()
            {
                Text = T("VoiceKeyerAudio"),
                Left = 25,
                Top = y,
                Width = 100
            });

            ComboBox cbSoundCards = new ComboBox()
            {
                Left = 130,
                Top = y,
                Width = 310,
                DropDownStyle = ComboBoxStyle.DropDownList
            };

            cbSoundCards.Items.Add(T("DefaultSoundCard"));

            List<string> soundCards = GetSoundCards();
            foreach (string card in soundCards)
            {
                cbSoundCards.Items.Add(card);
            }

            if (tempSoundId >= -1 && tempSoundId < soundCards.Count)
            {
                cbSoundCards.SelectedIndex = tempSoundId + 1;
            }
            else
            {
                cbSoundCards.SelectedIndex = 0;
            }

            f.Controls.Add(cbSoundCards);
            y += 30;

            // ==================== CAT control (frequency and mode) ====================
            AddHeader(f, T("CatControl"), ref y);

            f.Controls.Add(new Label()
            {
                Text = T("CatMode"),
                Left = 25,
                Top = y,
                Width = 100
            });

            ComboBox cbCatMode = new ComboBox()
            {
                Left = 130,
                Top = y,
                Width = 310,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            cbCatMode.Items.Add(T("CatAuto"));
            cbCatMode.Items.Add(T("CatRigctl"));
            cbCatMode.SelectedIndex = tempCatMode == "RIGCTL" ? 1 : 0;
            f.Controls.Add(cbCatMode);
            y += 26;

            f.Controls.Add(new Label()
            {
                Text = T("PttHost"),
                Left = 25,
                Top = y,
                Width = 100
            });

            TextBox tbCatHost = new TextBox()
            {
                Text = tempCatHost,
                Left = 130,
                Top = y,
                Width = 200
            };
            tbCatHost.TextChanged += (s, e) => tempCatHost = tbCatHost.Text;
            f.Controls.Add(tbCatHost);

            f.Controls.Add(new Label()
            {
                Text = T("PttRigctlPort"),
                Left = 340,
                Top = y,
                Width = 80
            });

            TextBox tbCatPort = new TextBox()
            {
                Text = tempCatRigctlPort.ToString(),
                Left = 420,
                Top = y,
                Width = 60
            };
            tbCatPort.TextChanged += (s, e) =>
            {
                if (int.TryParse(tbCatPort.Text, out int port) && port > 0 && port <= 65535)
                    tempCatRigctlPort = port;
            };
            f.Controls.Add(tbCatPort);

            // Host and port only matter when rigctl is the selected CAT source
            Action updateCatFields = () =>
            {
                bool isRigctl = tempCatMode == "RIGCTL";
                tbCatHost.Enabled = isRigctl;
                tbCatPort.Enabled = isRigctl;
            };

            cbCatMode.SelectedIndexChanged += (s, e) =>
            {
                tempCatMode = cbCatMode.SelectedIndex == 1 ? "RIGCTL" : "AUTO";
                updateCatFields();
            };

            updateCatFields();
            y += 26;

            // ==================== PTT control ====================
            AddHeader(f, T("PttControl"), ref y);

            f.Controls.Add(new Label()
            {
                Text = T("PttMode"),
                Left = 25,
                Top = y,
                Width = 100
            });

            ComboBox cbPttMode = new ComboBox()
            {
                Left = 130,
                Top = y,
                Width = 310,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            cbPttMode.Items.Add(T("PttVox"));
            cbPttMode.Items.Add(T("PttCom"));
            cbPttMode.Items.Add(T("PttRigctl"));
            cbPttMode.Items.Add(T("PttCommander"));
            cbPttMode.SelectedIndex = tempPttMode == "COM" ? 1
                : tempPttMode == "RIGCTL" ? 2
                : tempPttMode == "COMMANDER" ? 3 : 0;
            f.Controls.Add(cbPttMode);
            y += 26;

            ComboBox cbPttPort = AddComPortSetting(f, T("PttPort"), tempPttPort, (val) => tempPttPort = val,
                ref y, "", 130, 155);

            // The line selection sits on the same row as the port
            f.Controls.Add(new Label()
            {
                Text = T("PttLine"),
                Left = 292,
                Top = y - 22,
                Width = 55
            });

            ComboBox cbPttLine = new ComboBox()
            {
                Left = 350,
                Top = y - 26,
                Width = 60,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            cbPttLine.Items.Add("RTS");
            cbPttLine.Items.Add("DTR");
            cbPttLine.SelectedIndex = tempPttLine == "DTR" ? 1 : 0;
            cbPttLine.SelectedIndexChanged += (s, e) =>
            {
                tempPttLine = cbPttLine.SelectedIndex == 1 ? "DTR" : "RTS";
            };
            f.Controls.Add(cbPttLine);

            CheckBox chkPttInverted = new CheckBox()
            {
                Text = T("PttInverted"),
                Left = 130,
                Top = y,
                Width = 250,
                Checked = tempPttInverted
            };
            chkPttInverted.CheckedChanged += (s, e) => { tempPttInverted = chkPttInverted.Checked; };
            f.Controls.Add(chkPttInverted);
            y += 26;

            f.Controls.Add(new Label()
            {
                Text = T("PttHost"),
                Left = 25,
                Top = y,
                Width = 100
            });

            TextBox tbPttHost = new TextBox()
            {
                Text = tempPttHost,
                Left = 130,
                Top = y,
                Width = 120
            };
            tbPttHost.TextChanged += (s, e) => tempPttHost = tbPttHost.Text;
            f.Controls.Add(tbPttHost);

            f.Controls.Add(new Label()
            {
                Text = T("PttRigctlPort"),
                Left = 258,
                Top = y,
                Width = 80
            });

            TextBox tbPttRigctlPort = new TextBox()
            {
                Text = tempPttRigctlPort.ToString(),
                Left = 340,
                Top = y,
                Width = 60
            };
            tbPttRigctlPort.TextChanged += (s, e) => int.TryParse(tbPttRigctlPort.Text, out tempPttRigctlPort);
            f.Controls.Add(tbPttRigctlPort);
            y += 26;

            // Only the fields of the selected PTT mode stay usable
            Action updatePttFields = () =>
            {
                bool isCom = tempPttMode == "COM";
                bool isRigctl = tempPttMode == "RIGCTL";

                cbPttPort.Enabled = isCom;
                cbPttLine.Enabled = isCom;
                chkPttInverted.Enabled = isCom;
                tbPttHost.Enabled = isRigctl;
                tbPttRigctlPort.Enabled = isRigctl;
            };

            cbPttMode.SelectedIndexChanged += (s, e) =>
            {
                tempPttMode = cbPttMode.SelectedIndex == 1 ? "COM"
                    : cbPttMode.SelectedIndex == 2 ? "RIGCTL"
                    : cbPttMode.SelectedIndex == 3 ? "COMMANDER" : "VOX";
                updatePttFields();
            };

            updatePttFields();

           


            // --- BUTTONS AT THE BOTTOM ---

            Button btnCancel = new Button()
            {
                Text = T("Cancel"),
                Top = y + 20,
                Left = 50,
                Width = 150,
                Height = 35,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.LightGray
            };
            btnCancel.Click += (s, e) => f.Close();

            Button btnSave = new Button()
            {
                Text = T("SaveRestart"),
                Top = y + 20,
                Left = 250,
                Width = 180,
                Height = 35,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.LightGreen,
                Font = new Font("Arial", 9, FontStyle.Bold)
            };

            btnSave.Click += (s, e) => {
                if (!IsValidLocator(tempLoc))
                {
                    MessageBox.Show(T("InvalidLocator"));
                    return;
                }

                tempSoundId = cbSoundCards.SelectedIndex - 1;

                // Copy the values into the real variables
                myCall = tempCall;
                homeLocator = tempLoc.Trim().ToUpperInvariant();
                pcClockMode = SunCalculator.NormalizeClockMode(tempPcClockMode);
                comPortName = tempPort;
                dxccPath = tempCsv;
                dayPath = tempDay;
                nightPath = tempNight;
                comBaudRate = tempBaud;
                cmdQuery = tempQ;
                cmdMove = tempM;
                udpEnabled = tempUdpEnabled;
                udpPort = tempUdpPort;
                udpTargetIp = tempUdpIp;
                dxClusterHost = tempDxHost;
                dxClusterPort = tempDxPort;
                dxClusterLogin = tempDxLogin;
                maxDxSpots = tempMaxDxSpots;

                activeWinKeyerPort = tempWkPort;
                activeSoundCardId = tempSoundId;
                currentLanguage = tempLanguage;

                // A COM PTT mode without a port is plain VOX operation
                activePttMode = (tempPttMode == "COM" && string.IsNullOrWhiteSpace(tempPttPort))
                    ? "VOX"
                    : tempPttMode;
                activePttPort = tempPttPort;
                activePttLine = tempPttLine;
                activePttInverted = tempPttInverted;
                activePttHost = tempPttHost;
                activePttRigctlPort = tempPttRigctlPort;

                // CAT source for the status line
                activeCatMode = tempCatMode;
                activeCatHost = tempCatHost;
                activeCatRigctlPort = tempCatRigctlPort;

                // Copy the SpotCollector values into the global variables
                useSpotCollector = tempUseSc;
                spotCollectorHost = tempScHost;
                spotCollectorPort = tempScPort;

                // Persist to config.ini
                SaveConfigToIni();

                // Pass the hardware settings directly to the status window
                SendeHardwareSetupAnWidget();

                // Restart the program cleanly
                Application.Restart();
            };

            f.Controls.Add(btnCancel);
            f.Controls.Add(btnSave);
            f.ShowDialog();
        }
        private void AddHeader(Form f, string title, ref int y)
        {
            Label lbl = new Label()
            {
                Text = title,
                Left = 15,
                Top = y,
                Width = 400,
                Height = 18,
                Font = new Font("Arial", 9, FontStyle.Bold),
                ForeColor = Color.Navy
            };

            f.Controls.Add(lbl);

            y += 22;
        }

      
        private TextBox AddSetting(
    Form f,
    string label,
    string currentVal,
    Action<string> updateAction,
    ref int y,
    bool isFile = false,
    string filter = "")
        {
            Label lbl = new Label()
            {
                Text = label,
                Left = 25,
                Top = y + 4,
                Width = 100,
                Height = 20
            };

            f.Controls.Add(lbl);

            int tbWidth =
                isFile ? 260 : 310;

            TextBox tb = new TextBox()
            {
                Text = currentVal,
                Left = 130,
                Top = y,
                Width = tbWidth,
                Height = 22
            };

            tb.TextChanged +=
                (s, e) => updateAction(tb.Text);

            f.Controls.Add(tb);

            if (isFile)
            {
                Button btnBrowse = new Button()
                {
                    Text = "...",
                    Left = 130 + tbWidth + 5,
                    Top = y - 1,
                    Width = 40,
                    Height = 24
                };

                btnBrowse.Click += (s, e) =>
                {
                    using (OpenFileDialog ofd =
                        new OpenFileDialog()
                        {
                            Filter = filter
                        })
                    {
                        if (ofd.ShowDialog() ==
                            DialogResult.OK)
                        {
                            string res =
                                ofd.FileName;

                            if (res.StartsWith(
                                ProgramDir))
                            {
                                res = res.Replace(
                                    ProgramDir,
                                    "");
                            }

                            tb.Text = res;
                        }
                    }
                };

                f.Controls.Add(btnBrowse);
            }

            y += 28;

            return tb;
        }

        private bool IsValidLocator(string loc)
        {
            if (string.IsNullOrWhiteSpace(loc)) return false;
            loc = loc.Trim().ToUpperInvariant();

            // Maidenhead locator: AA00AA, optionally extended by 2 or 4 characters
            // (AA00AA99 or AA00AA99AA). Field letters run from A to R (18 fields of
            // 20° x 10°), subsquare letters from A to X (24 subsquares).
            // Anything else (e.g. "ZZ99ZZ") would give coordinates outside ±90° / ±180°.
            if (loc.Length != 6 && loc.Length != 8 && loc.Length != 10) return false;

            bool ok = loc[0] >= 'A' && loc[0] <= 'R' && loc[1] >= 'A' && loc[1] <= 'R' &&
                      loc[2] >= '0' && loc[2] <= '9' && loc[3] >= '0' && loc[3] <= '9' &&
                      loc[4] >= 'A' && loc[4] <= 'X' && loc[5] >= 'A' && loc[5] <= 'X';

            if (ok && loc.Length >= 8)
                ok = loc[6] >= '0' && loc[6] <= '9' && loc[7] >= '0' && loc[7] <= '9';

            if (ok && loc.Length >= 10)
                ok = loc[8] >= 'A' && loc[8] <= 'X' && loc[9] >= 'A' && loc[9] <= 'X';

            return ok;
        }
        private void SaveConfigToIni()
        {
            try
            {
                // Re-escape the control characters for the INI file (\r becomes the text \\r)
                string saveQuery = cmdQuery.Replace("\r", "\\r");
                string saveMove = cmdMove.Replace("\r", "\\r");
                string saveClusterLogin = dxClusterLogin.Replace("\r", "\\r");
                string currentFilter = lastFilterMode;

                if (lastFilterMode == "LIST" && lastFilterBands.Count > 0)
                {
                    currentFilter += "|" + string.Join(",", lastFilterBands);
                }
                else if ((lastFilterMode == "BAND" || lastFilterMode == "BAND±1" || lastFilterMode == "BAND±2")
                         && lastFilterFreq > 0)
                {
                    currentFilter += "|" + lastFilterFreq.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
                }

                // Write section by section: foreign sections (e.g. [CW], [PHONE],
                // [WidgetFilter]) stay untouched.
                var sections = new Dictionary<string, IDictionary<string, string>>
                {
                    { "General", new Dictionary<string, string> {
                        { "Language", currentLanguage }, { "PcClockMode", pcClockMode } } },
                    { "User", new Dictionary<string, string> {
                        { "Callsign", myCall }, { "Locator", homeLocator } } },
                    { "Paths", new Dictionary<string, string> {
                        { "DXCC_CSV", dxccPath }, { "DayImage", dayPath }, { "NightImage", nightPath } } },
                    { "Rotor", new Dictionary<string, string> {
                        { "Port", comPortName }, { "BaudRate", comBaudRate.ToString() },
                        { "QueryCommand", saveQuery }, { "MoveCommand", saveMove } } },
                    { "UDP", new Dictionary<string, string> {
                        { "UDPEnabled", udpEnabled ? "1" : "0" }, { "UDPPort", udpPort.ToString() },
                        { "UDPTargetIP", udpTargetIp } } },
                    { "DXCluster", new Dictionary<string, string> {
                        { "DXClusterHost", dxClusterHost }, { "DXClusterPort", dxClusterPort.ToString() },
                        { "DXClusterLogin", saveClusterLogin }, { "MaxDXSpots", maxDxSpots.ToString() } } },
                    { "StatusWidget", new Dictionary<string, string> {
                        { "WinKeyerPort", activeWinKeyerPort }, { "SoundCardID", activeSoundCardId.ToString() },
                        { "PttMode", activePttMode }, { "PttPort", activePttPort },
                        { "PttLine", activePttLine }, { "PttInverted", activePttInverted ? "1" : "0" },
                        { "PttHost", activePttHost }, { "PttRigctlPort", activePttRigctlPort.ToString() },
                        { "CatMode", activeCatMode }, { "CatHost", activeCatHost },
                        { "CatRigctlPort", activeCatRigctlPort.ToString() } } },
                    { "SpotCollector", new Dictionary<string, string> {
                        { "SpotCollectorEnabled", useSpotCollector ? "1" : "0" },
                        { "SpotCollectorHost", spotCollectorHost },
                        { "SpotCollectorPort", spotCollectorPort.ToString() } } },
                    { "Filter", new Dictionary<string, string> { { "SpotFilter", currentFilter } } }
                };

                ConfigIni.WriteSections(sections);
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("SaveError") + ": " + ex.Message);
            }
        }

        private void StartUdpServer()
        {
            try
            {
                udpClient = new UdpClient(udpPort);

                udpClient.EnableBroadcast = true;


                fixedUdpTarget =
                    new IPEndPoint(
                        IPAddress.Parse(udpTargetIp),
                        udpPort);

                lastUdpSender =
                    new IPEndPoint(IPAddress.Any, 0);

                Task.Run(() => ReceiveUdpData());
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "UDP Init Fehler:\r\n" +
                    ex.ToString());
            }
        }
        private void ReceiveUdpData()
        {
            // DEBUG
            while (true)
            {
                try
                {
                    IPEndPoint ep =
                        new IPEndPoint(IPAddress.Any, 0);


                    byte[] data =   udpClient.Receive(ref ep);

                    // IMPORTANT:
                    lastUdpSender = ep;

                    string msg =
                        Encoding.UTF8.GetString(data);

                    File.AppendAllText(
                        ProgramFile("udp_receive_debug.txt"),
                        DateTime.Now.ToString() +
                        " FROM " +
                        ep.Address.ToString() +
                        ":" +
                        ep.Port.ToString() +
                        " -> " +
                        msg +
                        Environment.NewLine);

                    HandleUdpMessage(msg);
                }
                catch (Exception)
                {
                }
            }
        }
        
        private void SendReplyToSender(string msg)
        {
            if (lastUdpSender != null && udpClient != null)
            {
                byte[] data = Encoding.ASCII.GetBytes(msg);
                udpClient.Send(data, data.Length, lastUdpSender); // Uses lastUdpSender!
            }
        }
        private void HandleUdpMessage(string msg)
        {
            // debug
            File.AppendAllText(
    ProgramFile("udp_log.txt"),
    DateTime.Now.ToString() + " RX: " + msg + Environment.NewLine);
            try
            {
                // N1MM XML

                if (msg.StartsWith("<"))
                {
                    XDocument xml = XDocument.Parse(msg);

                   

                    XElement goazi = xml.Descendants("goazi").FirstOrDefault();

                    if (goazi != null)
                    {
                        string val =
                            goazi.Value.Replace(",", ".");

                        if (double.TryParse(
                                val,
                                System.Globalization.NumberStyles.Any,
                                System.Globalization.CultureInfo.InvariantCulture,
                                out double az))
                        {
                            SafeStartRotor((int)Math.Round(az));

                            SendRotorStatus();
                            return;
                        }
                    }

                    // Azimuth (DXView)

                    XElement azimuth =
                        xml.Descendants("azimuth").FirstOrDefault();

                    if (azimuth != null)
                    {
                        if (int.TryParse(azimuth.Value, out int az))
                        {
                            
                            if (targetHeading < 0 || Math.Abs(targetHeading - az) > 1)
                            {
                                SafeStartRotor(az);
                            }
                            SendRotorStatus();
                            return;
                        }
                    }
                    // Status query only
                    if (xml.Descendants("getazi").Any())
                    {
                        SendRotorStatus();
                    }
                }

                // DXView ASCII

                else if (msg.StartsWith("AZ="))
                {
                    string val = msg.Substring(3).Trim();

                    if (int.TryParse(val, out int az))
                    {
                        SafeStartRotor(az);

                        SendRotorStatus();
                    }
                }

                // Generic GET

                else if (msg.Contains("GET") ||
                         msg.Contains("STATUS"))
                {
                    SendRotorStatus();
                }
            }
            catch
            {
            }
        }

        private void SafeStartRotor(int az)
        {
            az = Math.Max(0, Math.Min(360, az));

            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action(() =>
                {
                    StartRotor(az);
                }));
            }
            else
            {
                StartRotor(az);
            }
        }



       

        private void SendRotorStatus()
        {
            try
            {
                string msg =
                    $"7 @ {(int)Math.Round(actualRotorHeading)}";

                byte[] data =
                    Encoding.ASCII.GetBytes(msg);

                IPEndPoint target =
                    new IPEndPoint(
                        IPAddress.Parse(udpTargetIp),
                        13010);

                udpClient.Send(
                    data,
                    data.Length,
                    target);

                File.AppendAllText(
                    ProgramFile("udp_send_debug.txt"),
                    DateTime.Now +
                    " TX -> " +
                    msg +
                    Environment.NewLine);
            }
            catch (Exception ex)
            {
                File.AppendAllText(
                    ProgramFile("udp_error.txt"),
                    ex.ToString() +
                    Environment.NewLine);
            }
        }
        private void SendXmlRotorStatus()
        {
            try
            {
                if (udpClient == null)
                    return;

                int az = (int)Math.Round(actualRotorHeading);

                string xml =
        $@"<?xml version=""1.0"" encoding=""utf-8""?>
        <rotor>
            <azimuth>{az}</azimuth>
        </rotor>";

                byte[] data = Encoding.UTF8.GetBytes(xml);

                IPEndPoint target =
                    lastUdpSender ?? fixedUdpTarget;

                udpClient.Send(data, data.Length, target);
            }
            catch
            {
            }
        }
        private void StartDxCluster()
        {
            // 1. THE ORIGINAL DX CLUSTER TASK (telnet TCP)
            Task.Run(() =>
            {
                try
                {
                    dxClusterClient = new TcpClient();
                    dxClusterClient.Connect(dxClusterHost, dxClusterPort);

                    NetworkStream ns = dxClusterClient.GetStream();
                    dxReader = new StreamReader(ns);
                    dxWriter = new StreamWriter(ns) { AutoFlush = true };

                    dxWriter.Write(dxClusterLogin);

                    StringBuilder connectMessage = new StringBuilder();

                    for (int i = 0; i < 15; i++)
                    {
                        string welcomeLine = dxReader.ReadLine();
                        if (welcomeLine != null)
                        {
                            connectMessage.AppendLine(welcomeLine);
                            if (welcomeLine.Contains("Welcome") || welcomeLine.Contains("logged in") || welcomeLine.Contains(">"))
                            {
                                // Optional cancellation point
                            }
                        }
                    }

                    if (this.IsHandleCreated)
                    {
                        this.BeginInvoke(new Action(() =>
                        {
                            MessageBox.Show(
                                connectMessage.ToString(),
                                "DX-Cluster Connect Debug",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Information);
                        }));
                    }

                    while (true)
                    {
                        string line = dxReader.ReadLine();
                        if (string.IsNullOrWhiteSpace(line)) continue;

                        // Feeds the central parser
                        ParseDxSpot(line);
                    }
                }
                catch (Exception ex)
                {
                    File.AppendAllText(ProgramFile("dxcluster_error.txt"), DateTime.Now.ToString() + " -> " + ex.ToString() + Environment.NewLine);
                }
            });
            // 2. EXTENDED TASK FOR SPOTCOLLECTOR
            if (useSpotCollector)
            {
                Task.Run(async () =>
                {
                    string url = $"http://{spotCollectorHost}:{spotCollectorPort}/spots";

                    while (true)
                    {
                        try
                        {
                            // 1. Fetch the HTML from the SpotCollector web server
                            string html = await httpClient.GetStringAsync(url);


                            // 2. Check the MD5 hash (change detection)
                            string currentHash = GetStringHash(html);
                            if (currentHash != lastHtmlHash)
                            {
                                lastHtmlHash = currentHash;

                                // 3. Extract the content of the <pre> tag
                                var preMatch = Regex.Match(html, @"(?s)<pre>(.*?)</pre>", RegexOptions.IgnoreCase);
                                if (!preMatch.Success)
                                {
                                    continue;
                                }

                                string rawLinesBlock = preMatch.Groups[1].Value;
                                string[] rawLines = rawLinesBlock.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);

                                int processedSpotsCount = 0;

                                foreach (string rawLine in rawLines)
                                {
                                    // Check whether the line contains a <span> block
                                    var spanMatch = Regex.Match(rawLine, @"<span[^>]*>(.*?)</span[^>]*>", RegexOptions.IgnoreCase);
                                    if (spanMatch.Success)
                                    {
                                        string fullText = Regex.Replace(spanMatch.Groups[1].Value, @"<[^>]*>", "");
                                        fullText = fullText.Replace("&nbsp;", " ");

                                        string timeUtc = "0000";
                                        string notes = "";
                                        string leftPart = fullText;

                                        var timeMatch = Regex.Match(fullText, @"(.*?)(\d{2}-[A-Za-z]{3}-\d{2}\s+(\d{4})Z)(.*)$");
                                        if (timeMatch.Success)
                                        {
                                            leftPart = timeMatch.Groups[1].Value;
                                            timeUtc = timeMatch.Groups[3].Value;
                                            string rightPart = timeMatch.Groups[4].Value;

                                            string cleanedRight = Regex.Replace(rightPart, @"^\s*([A-Z0-9\*\-]+\s+)?(\d+%?\s+)?(\d+%?\s+)?", "");
                                            notes = WebUtility.HtmlDecode(cleanedRight).Trim();
                                        }

                                        string[] parts = Regex.Split(leftPart, @"\s{2,}");
                                        parts = Array.FindAll(parts, p => !string.IsNullOrEmpty(p));

                                        if (parts.Length >= 4)
                                        {
                                            string callsign = parts[0].Trim();
                                            string dxcc = parts[1].Trim();
                                            string freq = parts[2].Trim();
                                            string mode = parts[3].Trim();
                                            string source = parts.Length > 4 ? parts[4].Trim() : "LOCAL";

                                            if (Regex.IsMatch(dxcc, @"^[\d\.,]+$"))
                                            {
                                                source = mode; mode = freq; freq = dxcc; dxcc = "Unknown";
                                            }

                                            var sourceMatch = Regex.Match(source, @"^([A-Z0-9\/]+)");
                                            if (sourceMatch.Success) { source = sourceMatch.Groups[1].Value; }

                                            string clusterLine = GetDxClusterString(source, freq, callsign, notes, timeUtc, true);

                                         
                                            ParseDxSpot(clusterLine);
                                            processedSpotsCount++;
                                        }
                                    }
                                }

                            }
                        }
                        catch (HttpRequestException httpEx)
                        {
                            // If the web server is offline or the port is wrong, execution jumps here immediately:
                            File.AppendAllText(ProgramFile("spotcollector_error.txt"), DateTime.Now.ToString() + " -> HTTP-Fehler (Server offline?): " + httpEx.Message + Environment.NewLine);

                            // Optional: one-time UI warning on the first failed attempt
                            System.Diagnostics.Debug.WriteLine("SpotCollector Webserver nicht erreichbar. Läuft SpotCollector und ist der Port korrekt?");
                        }
                        catch (Exception ex)
                        {
                            File.AppendAllText(ProgramFile("spotcollector_error.txt"), DateTime.Now.ToString() + " -> " + ex.Message + Environment.NewLine);
                        }

                        await Task.Delay(10000);
                    }
                });
            }
          
        }
        // --- Helper function: create an MD5 hash ---
        private string GetStringHash(string inputString)
        {
            using (var md5 = System.Security.Cryptography.MD5.Create())
            {
                byte[] bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(inputString));
                StringBuilder sb = new StringBuilder();
                foreach (byte b in bytes) { sb.Append(b.ToString("x2")); }
                return sb.ToString();
            }
        }

        // --- Helper function: format the line like a real telnet cluster string ---
        private string GetDxClusterString(string sourceCall, string freq, string callsign, string notes, string timeUtc, bool isSpotCollector = false)
        {
            string sourceWithColon = sourceCall.Trim() + ":";
            string cleanFreq = freq.Replace(".", "").Replace(",", ".");
            if (!cleanFreq.Contains(".")) { cleanFreq += ".0"; }

            string cleanNotes = notes.Trim();

            // Truncate to 30 characters so the cluster layout stays aligned
            if (cleanNotes.Length > 30) { cleanNotes = cleanNotes.Substring(0, 30); }

            string prefix = $"DX de {sourceWithColon}";

            // C# equivalent of PowerShell's -f operator (-15 left aligned, 9 right aligned etc.)
            return string.Format("{0,-15} {1,9}  {2,-13} {3,-30} {4}Z", prefix, cleanFreq, callsign, cleanNotes, timeUtc);
        }
        

        private string ExtractCallsign(string line)
        {
            // Cluster lines usually look like: "DX de DL4SDW: 14020.0 K1ABC ..."
            var parts = line.Split(' ');
            foreach (var p in parts)
            {
                if (!string.IsNullOrWhiteSpace(p) && p.Any(char.IsLetter))
                {
                    // Very simple heuristic: first word that contains letters/digits
                    return p.Trim();
                }
            }
            return "UNKNOWN";
        }


        
        private void ParseDxSpot(string line)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(line))
                    return;

                // 1. Trim unimportant control characters at the beginning and the end
                line = line.Trim();

                // 2. Regular expression: looks for exactly 4 digits and a 'Z' (the cluster time)
                var matchTime = System.Text.RegularExpressions.Regex.Match(line, @"\d{4}Z");

                if (matchTime.Success)
                {
                    // Cut the line exactly after the "Z" of the time
                    int endOfTimeIndex = matchTime.Index + matchTime.Length;
                    line = line.Substring(0, endOfTimeIndex);
                }
                else
                {
                    // If it is not a classic cluster message with a time, ignore it
                    return;
                }

                // Safety check: does the cleaned line start with "DX de"?
                if (!line.StartsWith("DX de"))
                    return;

                // From here on the working parsing code continues unchanged:
                string[] parts = line.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

                if (parts.Length < 5)
                    return;

                string dxCall = parts[4].Trim().ToUpper();

                // --- WATERTIGHT DXCC AND PORTABLE DETECTION ---
                DXCCData match = null;
                int longestMatchLength = 0;
                char? forcedDistrict = null;
                string mainCallpart = dxCall;

                if (dxCall.Contains("/"))
                {
                    // First filter out pure status additions to keep the array clean
                    List<string> callParts = dxCall.Split('/').ToList();
                    callParts.RemoveAll(p => p == "P" || p == "M" || p == "MM" || p == "AM" || p == "QRP" || string.IsNullOrWhiteSpace(p));

                    if (callParts.Count > 0)
                    {
                        // CASE 1: single-digit district suffix at the end (e.g. IQ4DCL/6 or W6CW/1)
                        if (callParts.Count == 2 && callParts[1].Length == 1 && char.IsDigit(callParts[1][0]))
                        {
                            forcedDistrict = callParts[1][0];
                            mainCallpart = callParts[0]; // The base call sign determines the country
                        }
                        // CASE 2: country prefix is at the FRONT (e.g. YU/UA9FB or F/DL1BKR)
                        // If the front part is shorter than or equal in length to the rear part and is not a digit
                        else if (callParts[0].Length <= 3 && !callParts[0].Any(char.IsDigit))
                        {
                            mainCallpart = callParts[0]; // The front part (e.g. "YU" or "F") is the REAL DXCC country!

                            // If the rear part contains a digit for a district, remember it
                            var numMatch = System.Text.RegularExpressions.Regex.Match(callParts[1], @"\d");
                            if (numMatch.Success) forcedDistrict = numMatch.Value[0];
                        }
                        // CASE 3: country prefix is at the END (e.g. DL1AA/W6 or G4XYZ/VE3)
                        else
                        {
                            mainCallpart = callParts[callParts.Count - 1]; // The last part is the target country
                        }
                    }
                }

                // Exact DXCC lookup based on the isolated main part (mainCallpart)
                // IMPORTANT: part.StartsWith(prefix) ensures that "F" does not trigger "FK" (New Caledonia)!
                longestMatchLength = 0;
                foreach (var dxcc in dxccList)
                {
                    string cleanPrefix = dxcc.Prefix.Trim().ToUpper();

                    if (mainCallpart.StartsWith(cleanPrefix))
                    {
                        if (cleanPrefix.Length > longestMatchLength)
                        {
                            match = dxcc;
                            longestMatchLength = cleanPrefix.Length;
                        }
                    }
                }

                if (match == null)
                    return;

                // --- DETERMINATION OF THE VALID ZONE ---
                char district = ' ';
                if (forcedDistrict.HasValue)
                {
                    district = forcedDistrict.Value;
                }
                else
                {
                    // If no portable zone was forced, use the digit from the call sign
                    System.Text.RegularExpressions.Match numMatch = System.Text.RegularExpressions.Regex.Match(dxCall, @"\d");
                    if (numMatch.Success)
                    {
                        district = numMatch.Value[0];
                    }
                }

                // --- REPOSITIONING WHEN A VALID ZONE IS GIVEN ---
                if (district != ' ')
                {
                    string matchNameUpper = match.Name.ToUpper();

                    // 1. USA (W, K, N)
                    if (match.Prefix == "W" || match.Prefix == "K" || match.Prefix == "N" || matchNameUpper.Contains("UNITED STATES") || matchNameUpper.Contains("USA"))
                    {
                        match = CloneDXCCWithDistrict(match, district);
                        switch (district)
                        {
                            case '1': match.Lat = 43.0; match.Lon = -71.5; break;
                            case '2': match.Lat = 41.5; match.Lon = -74.5; break;
                            case '3': match.Lat = 40.5; match.Lon = -77.0; break;
                            case '4': match.Lat = 33.5; match.Lon = -82.0; break;
                            case '5': match.Lat = 31.5; match.Lon = -98.0; break;
                            case '6': match.Lat = 37.0; match.Lon = -120.0; break;
                            case '7': match.Lat = 44.0; match.Lon = -115.0; break;
                            case '8': match.Lat = 41.0; match.Lon = -83.5; break;
                            case '9': match.Lat = 40.5; match.Lon = -88.5; break;
                            case '0': match.Lat = 41.0; match.Lon = -99.0; break;
                        }
                    }
                    // 2. CANADA (VE, VA)
                    else if (match.Prefix.StartsWith("VE") || match.Prefix.StartsWith("VA") || matchNameUpper.Contains("CANADA"))
                    {
                        match = CloneDXCCWithDistrict(match, district);
                        switch (district)
                        {
                            case '1': match.Lat = 45.5; match.Lon = -63.5; break;
                            case '2': match.Lat = 52.0; match.Lon = -72.0; break;
                            case '3': match.Lat = 49.0; match.Lon = -84.0; break;
                            case '4': match.Lat = 52.0; match.Lon = -97.0; break;
                            case '5': match.Lat = 53.0; match.Lon = -106.0; break;
                            case '6': match.Lat = 54.0; match.Lon = -115.0; break;
                            case '7': match.Lat = 54.0; match.Lon = -125.0; break;
                            case '8': match.Lat = 65.0; match.Lon = -115.0; break;
                            case '9': match.Lat = 46.5; match.Lon = -66.0; break;
                            case '0': match.Lat = 47.5; match.Lon = -53.0; break;
                        }
                    }
                    // 3. ITALY (I)
                    else if (match.Prefix == "I" || matchNameUpper.Contains("ITALY") || matchNameUpper == "ITALIA")
                    {
                        match = CloneDXCCWithDistrict(match, district);
                        switch (district)
                        {
                            case '1': match.Lat = 45.0; match.Lon = 7.5; break;
                            case '2': match.Lat = 45.7; match.Lon = 9.8; break;
                            case '3': match.Lat = 45.5; match.Lon = 11.5; break;
                            case '4': match.Lat = 44.5; match.Lon = 11.0; break;
                            case '5': match.Lat = 43.7; match.Lon = 11.2; break;
                            case '6': match.Lat = 42.9; match.Lon = 13.5; break;
                            case '7': match.Lat = 41.0; match.Lon = 16.5; break;
                            case '8': match.Lat = 40.5; match.Lon = 15.0; break;
                            case '9': match.Lat = 37.5; match.Lon = 14.0; break;
                            case '0': match.Lat = 41.9; match.Lon = 12.5; break;
                        }
                    }
                    // 4. AUSTRALIA (VK)
                    else if (match.Prefix.StartsWith("VK") || matchNameUpper.Contains("AUSTRALIA"))
                    {
                        match = CloneDXCCWithDistrict(match, district);
                        switch (district)
                        {
                            case '1': match.Lat = -35.3; match.Lon = 149.1; break;
                            case '2': match.Lat = -32.0; match.Lon = 147.0; break;
                            case '3': match.Lat = -37.0; match.Lon = 144.0; break;
                            case '4': match.Lat = -23.0; match.Lon = 144.0; break;
                            case '5': match.Lat = -30.0; match.Lon = 135.0; break;
                            case '6': match.Lat = -26.0; match.Lon = 121.0; break;
                            case '7': match.Lat = -42.0; match.Lon = 146.5; break;
                            case '8': match.Lat = -20.0; match.Lon = 133.0; break;
                        }
                    }
                    // 5. BRAZIL (PY)
                    else if (match.Prefix.StartsWith("PY") || match.Prefix.StartsWith("PP") || matchNameUpper.Contains("BRAZIL"))
                    {
                        match = CloneDXCCWithDistrict(match, district);
                        switch (district)
                        {
                            case '1': match.Lat = -22.5; match.Lon = -43.0; break;
                            case '2': match.Lat = -22.0; match.Lon = -48.0; break;
                            case '3': match.Lat = -30.0; match.Lon = -53.0; break;
                            case '4': match.Lat = -19.0; match.Lon = -44.5; break;
                            case '5': match.Lat = -25.0; match.Lon = -51.0; break;
                            case '6': match.Lat = -12.0; match.Lon = -40.0; break;
                            case '7': match.Lat = -7.0; match.Lon = -37.0; break;
                            case '8': match.Lat = -4.0; match.Lon = -53.0; break;
                            case '9': match.Lat = -16.0; match.Lon = -53.0; break;
                        }
                    }
                    // 6. JAPAN SPECIAL LOGIC
                    else if (match.Prefix.StartsWith("JA") || match.Prefix.StartsWith("JH") || match.Prefix.StartsWith("JR") || matchNameUpper == "JAPAN")
                    {
                        // SPECIAL CASE OGASAWARA (JD1): it is its own DXCC entity and is skipped
                        if (dxCall.StartsWith("JD1"))
                        {
                            // No change
                        }
                        else
                        {
                            match = CloneDXCCWithDistrict(match, district);
                            switch (district)
                            {
                                case '1': match.Lat = 35.7; match.Lon = 139.7; break;
                                case '2': match.Lat = 35.0; match.Lon = 136.9; break;
                                case '3': match.Lat = 34.7; match.Lon = 135.5; break;
                                case '4': match.Lat = 34.4; match.Lon = 132.5; break;
                                case '5': match.Lat = 33.8; match.Lon = 133.5; break;
                                case '6':
                                    if (dxCall.StartsWith("JR6") || dxCall.StartsWith("JS6"))
                                    {
                                        match.Name += " (Okinawa)";
                                        match.Lat = 26.3; match.Lon = 127.8;
                                    }
                                    else
                                    {
                                        match.Lat = 32.6; match.Lon = 130.4;
                                    }
                                    break;
                                case '7': match.Lat = 38.3; match.Lon = 140.9; break;
                                case '8': match.Lat = 43.1; match.Lon = 141.4; break;
                                case '9': match.Lat = 36.6; match.Lon = 136.6; break;
                                case '0': match.Lat = 36.6; match.Lon = 138.2; break;
                            }
                        }
                    }
                }

                // Create the spot
                DXSpot spot = new DXSpot()
                {
                    Call = dxCall,
                    FullMessage = line,
                    Lat = match.Lat,
                    Lon = match.Lon,
                    Time = GetUtcNow(),
                    FrequencyMHz = ExtractFrequency(line)
                };

                // ====================== INTERNAL STORAGE AND FILTER ======================
                lock (allDxSpots)
                {
                    // Remove duplicates
                    allDxSpots.RemoveAll(s => s.Call == spot.Call);

                    // Add the new spot
                    allDxSpots.Insert(0, spot);

                    // Limit the overall list (keep the last 300 spots)
                    while (allDxSpots.Count > 300)
                        allDxSpots.RemoveAt(allDxSpots.Count - 1);

                    // Update the filtered list
                    UpdateFilteredSpots();
                }

                if (this.IsHandleCreated)
                {
                    this.BeginInvoke(new Action(() => this.Invalidate()));
                }
            }
            catch (Exception ex)
            {
                File.AppendAllText(ProgramFile("parse_error.log"), DateTime.Now + " Parse Error: " + ex.Message + "\nLine: " + line + "\n");
            }
        }
        private void UpdateFilteredSpots()
        {
            List<DXSpot> localCopy;
            lock (allDxSpots)
            {
                localCopy = allDxSpots.Where(s => s != null).ToList();
            }

            // 1. Apply the filter (band filter etc.)
            var filtered = localCopy
                .Where(SpotMatchesFilter)
                .ToList();

            // 2. IMPORTANT: keep only the most recent spots
            if (filtered.Count > maxDxSpots)
            {
                // Since the newest spots are at the front (index 0) of allDxSpots,
                // a simple .Take() is enough
                filtered = filtered.Take(maxDxSpots).ToList();
            }

            UpdateSpotDisplay(filtered);
        }

        private double ExtractFrequency(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return 0.0;

        // Regex: 4-5 digits, dot, 1-3 digits, with a space before and after
        Match m = Regex.Match(line, @"\s(\d{4,5}\.\d{1,3})\s");

        if (m.Success)
        {
            string freqToken = m.Groups[1].Value.Replace(',', '.');

            if (double.TryParse(freqToken,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out double freqKHz))
            {
                // Convert kHz to MHz
                return freqKHz / 1000.0;
            }
        }

        return 0.0;
    }





    private DXCCData CloneDXCCWithDistrict(DXCCData original, char district)
        {
            return new DXCCData()
            {
                Prefix = original.Prefix,
                Name = original.Name + " (Zone " + district + ")",
                Cont = original.Cont,
                CQ = original.CQ,
                ITU = original.ITU
            };
        }




        private void DrawDxSpots(Graphics g)
        {
            // Create a variable for the local copy
            System.Collections.Generic.List <DXSpot> spotsCopy;

            // 1. STEP: lock the list and immediately take a snapshot (copy)
            lock (dxSpots)
            {
                            spotsCopy = dxSpots.ToList();
            } 
            // The lock is released again right here. This also relieves the UI!

           
            // 2. STEP: draw and group on the absolutely safe copy
            using (Font font = new Font("Consolas", 8, FontStyle.Bold))
            {
                // .Where(s => s != null) filters out the "ghost spots"!
                var groupedSpots = spotsCopy
                    .Where(s => s != null)
                    .GroupBy(s =>
                    {
                        Point p = LatLonToPixel(
                            s.Lat,
                            s.Lon,
                            this.ClientSize.Width,
                            this.ClientSize.Height);

                        return $"{p.X}_{p.Y}";
                    }).ToList();

                foreach (var group in groupedSpots)
                {
                    var firstSpot = group.First();

                    Point p = LatLonToPixel(
                        firstSpot.Lat,
                        firstSpot.Lon,
                        this.ClientSize.Width,
                        this.ClientSize.Height);

                    // Marker
                    g.FillRectangle(
                        Brushes.Red,
                        p.X - 3,
                        p.Y - 3,
                        6,
                        6);

                    // Calls one below the other
                    int offsetY = 0;

                    foreach (var spot in group)
                    {
                        float textX = p.X + 8;
                        float textY = p.Y - 6 + offsetY;

                        // Shadow
                        g.DrawString(
                            spot.Call,
                            font,
                            Brushes.Black,
                            textX + 1,
                            textY + 1);

                        // Main text
                        g.DrawString(
                            spot.Call,
                            font,
                            Brushes.White,
                            textX,
                            textY);

                        offsetY += 10;
                    }
                }
            }
        }
        
        private void LoadRotorPresets()
        {
            rotorPresets.Clear();

            string path = ProgramFile("rotator.ini");

            if (!File.Exists(path))
                return;

            string currentSection = "";

            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();

                if (string.IsNullOrWhiteSpace(line))
                    continue;

                if (line.StartsWith(";"))
                    continue;

                // [Yaesu GS-232]
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    currentSection =
                        line.Substring(1, line.Length - 2);

                    rotorPresets[currentSection] =
                        new RotorPreset();

                    continue;
                }

                if (string.IsNullOrEmpty(currentSection))
                    continue;

                string[] parts =
                    line.Split(new char[] { '=' }, 2);

                if (parts.Length != 2)
                    continue;

                string key =
                    parts[0].Trim().ToLower();

                string value =
                    parts[1].Trim();

                RotorPreset preset =
                    rotorPresets[currentSection];

                switch (key)
                {
                    case "baud":
                        int.TryParse(value, out int baud);
                        preset.Baud = baud;
                        break;

                    case "move":
                        preset.MoveCommand = value;
                        break;

                    case "query":
                        preset.QueryCommand = value;
                        break;
                }
            }
        }
    }
    public class RotorPreset
    {
        public int Baud { get; set; }

        public string MoveCommand { get; set; }

        public string QueryCommand { get; set; }
    }
    public class DXSpot
    {
        public string Call { get; set; }

        public string FullMessage { get; set; }

        public double Lat { get; set; }

        public double Lon { get; set; }

        public DateTime Time { get; set; }
        // NEW: frequency in MHz
        public double FrequencyMHz { get; set; }
    }
}
