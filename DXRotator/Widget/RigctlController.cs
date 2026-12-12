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

using System;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;

namespace DXRotator.Widget
{
    /// <summary>
    /// CAT control through the Hamlib rigctld server. The protocol is plain text,
    /// one command per line: "f" reads the frequency, "F hz" sets it, "m" reads the
    /// mode and "M mode passband" sets it. Every command opens its own short-lived
    /// connection, which keeps the client stateless and tolerant against a rigctld
    /// that is started or stopped while the program is running.
    /// </summary>
    public class RigctlController
    {
        private const int ConnectTimeoutMs = 1200;
        private const int ReplyTimeoutMs = 1500;

        private string _host = "127.0.0.1";
        private int _port = 4532;

        public event EventHandler<string> OnLogMessage;

        public RigctlController(string host = "127.0.0.1", int port = 4532)
        {
            Configure(host, port);
        }

        public string Host => _host;
        public int Port => _port;

        public void Configure(string host, int port)
        {
            if (!string.IsNullOrWhiteSpace(host)) _host = host.Trim();
            if (port > 0 && port <= 65535) _port = port;
        }

        private void Log(string message) => OnLogMessage?.Invoke(this, message);

        // ==================== Reading the radio state ====================

        /// <summary>
        /// Reads frequency and mode. Returns false when the server cannot be reached,
        /// so the caller can show the radio as disconnected.
        /// </summary>
        public bool TryReadState(out double frequencyMHz, out string mode)
        {
            frequencyMHz = 0;
            mode = string.Empty;

            string reply;
            if (!TrySend("f", out reply))
                return false;

            long frequencyHz;
            if (!long.TryParse(reply.Trim(), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out frequencyHz) || frequencyHz <= 0)
            {
                Log($"rigctl: unbrauchbare Frequenzantwort '{reply.Trim()}'");
                return false;
            }

            frequencyMHz = frequencyHz / 1000000.0;

            // The mode is a second request. A failure here keeps the frequency,
            // because many radios still report the frequency while the mode is
            // not readable (for example during a band change).
            if (TrySend("m", 2, out reply))
            {
                mode = MapFromRigctlMode(reply);
            }

            return true;
        }

        // ==================== Writing to the radio ====================

        public bool SetFrequency(double frequencyMHz)
        {
            long frequencyHz = (long)Math.Round(frequencyMHz * 1000000.0);
            string reply;

            bool ok = TrySend("F " + frequencyHz.ToString(CultureInfo.InvariantCulture), out reply);
            if (ok)
                Log($"rigctl: Frequenz gesetzt → {frequencyHz} Hz");
            else
                Log("rigctl: Frequenz konnte nicht gesetzt werden");

            return ok;
        }

        public bool SetMode(string mode)
        {
            string rigctlMode = MapToRigctlMode(mode);
            string reply;

            // Passband 0 lets the radio apply its own default filter width, which
            // keeps the behaviour identical to a manual mode change on the device.
            bool ok = TrySend($"M {rigctlMode} 0", out reply);
            if (ok)
                Log($"rigctl: Modus gesetzt → {rigctlMode}");
            else
                Log($"rigctl: Modus {rigctlMode} konnte nicht gesetzt werden");

            return ok;
        }

        // ==================== Mode names ====================

        // rigctld reports the mode on the first line, the passband on the second
        private static string MapFromRigctlMode(string reply)
        {
            if (string.IsNullOrWhiteSpace(reply)) return "---";

            string[] lines = reply.Replace("\r", string.Empty).Split('\n');
            string mode = lines[0].Trim().ToUpperInvariant();

            switch (mode)
            {
                case "CWR": return "CW-R";
                case "RTTYR": return "RTTY-R";
                case "PKTUSB": return "DATA-U";
                case "PKTLSB": return "DATA-L";
                case "PKTFM": return "DATA-FM";
                case "": return "---";
                default: return mode;
            }
        }

        private static string MapToRigctlMode(string mode)
        {
            string m = (mode ?? string.Empty).Trim().ToUpperInvariant();

            switch (m)
            {
                case "CW-R": return "CWR";
                case "RTTY-R": return "RTTYR";
                case "DATA-U": return "PKTUSB";
                case "DATA-L": return "PKTLSB";
                case "DATA-FM": return "PKTFM";
                case "": return "USB";
                default: return m;
            }
        }

        // ==================== Transport ====================

        /// <summary>
        /// Sends one command line and reads the reply. Returns false when the
        /// connection fails or the server answers with an error code.
        /// </summary>
        private bool TrySend(string command, out string reply)
        {
            return TrySend(command, 1, out reply);
        }

        /// <summary>
        /// Sends one command line and reads the requested number of reply lines.
        /// Almost every command answers with a single line; only "m" returns the
        /// mode and the passband on two lines.
        /// </summary>
        private bool TrySend(string command, int expectedLines, out string reply)
        {
            reply = string.Empty;

            try
            {
                using (TcpClient client = new TcpClient())
                {
                    IAsyncResult connect = client.BeginConnect(_host, _port, null, null);
                    if (!connect.AsyncWaitHandle.WaitOne(ConnectTimeoutMs))
                    {
                        Log($"rigctl: {_host}:{_port} antwortet nicht");
                        return false;
                    }
                    client.EndConnect(connect);

                    client.ReceiveTimeout = ReplyTimeoutMs;

                    using (NetworkStream stream = client.GetStream())
                    {
                        byte[] data = Encoding.ASCII.GetBytes(command + "\n");
                        stream.Write(data, 0, data.Length);
                        stream.Flush();

                        reply = ReadReply(stream, expectedLines);
                    }
                }

                string trimmed = reply.Trim();

                if (trimmed.StartsWith("RPRT", StringComparison.OrdinalIgnoreCase))
                {
                    int code;
                    string number = trimmed.Substring(4).Trim();
                    if (int.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out code))
                        return code == 0;
                    return false;
                }

                return trimmed.Length > 0;
            }
            catch (Exception ex)
            {
                Log($"rigctl-Fehler ({command}): {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Reads exactly the expected number of lines. A read timeout ends the
        /// loop, so a terse answer from the server cannot block the caller.
        /// </summary>
        private static string ReadReply(NetworkStream stream, int expectedLines)
        {
            var builder = new StringBuilder();
            byte[] buffer = new byte[256];
            int lines = 0;

            while (lines < expectedLines)
            {
                int read;
                try
                {
                    read = stream.Read(buffer, 0, buffer.Length);
                }
                catch (IOException)
                {
                    break;
                }

                if (read <= 0) break;

                string chunk = Encoding.ASCII.GetString(buffer, 0, read);
                builder.Append(chunk);

                foreach (char c in chunk)
                {
                    if (c == '\n') lines++;
                }
            }

            return builder.ToString();
        }
    }
}
