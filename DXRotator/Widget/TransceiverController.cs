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
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace DXRotator.Widget
{
    public class TransceiverController
    {
        private readonly string _host;
        private readonly int _port;
        private readonly int _n1mmPort;

        public event EventHandler<string> OnLogMessage;

        public TransceiverController(string commanderHost = "127.0.0.1", int commanderPort = 52002, int n1mmPort = 13064)
        {
            _host = commanderHost;
            _port = commanderPort;
            _n1mmPort = n1mmPort;
        }

        private void Log(string message) => OnLogMessage?.Invoke(this, message);

        // ==================== Commander (TCP) ====================

        private void SendCommanderCommand(string command)
        {
            try
            {
                using (TcpClient client = new TcpClient())
                {
                    client.Connect(_host, _port);
                    using (NetworkStream stream = client.GetStream())
                    {
                        byte[] data = Encoding.ASCII.GetBytes(command);
                        stream.Write(data, 0, data.Length);
                        stream.Flush();
                    }
                }
                Log($"TX → Commander: {command}");
            }
            catch (Exception ex)
            {
                Log($"Commander TCP-Fehler: {ex.Message}");
            }
        }

        public void SetFrequency(double freqMHz)
        {
            try
            {
                int freqKHz = (int)(freqMHz * 1000);
                string freqStr = freqKHz.ToString();
                string parameter = $"<xcvrfreq:{freqStr.Length}>{freqStr}";
                string command = $"<command:10>CmdSetFreq<parameters:{parameter.Length}>{parameter}";
                SendCommanderCommand(command);
            }
            catch (Exception ex)
            {
                Log($"SetFrequency Fehler: {ex.Message}");
            }
        }

        public void SetMode(string mode)
        {
            try
            {
                string upperMode = mode.ToUpper();

                string modeParameter = $"<1:{mode.Length}>{mode}";
                string command = $"<command:10>CmdSetMode<parameters:{modeParameter.Length}>{modeParameter}";
                SendCommanderCommand(command);

                Thread.Sleep(180);

                if (upperMode == "CW" || upperMode == "CW-R")
                {
                    SendCommanderCommand("<command:10>CmdSetFilter<parameters:7><1:3>500");
                    Log("CW-Modus mit 500 Hz Filter gesetzt");
                }
                else if (upperMode == "USB" || upperMode == "LSB" || upperMode.Contains("DATA"))
                {
                    SendCommanderCommand("<command:10>CmdSetFilter<parameters:8><1:4>3000");
                    Log($"Modus {mode} mit 3000 Hz Filter gesetzt");
                }
            }
            catch (Exception ex)
            {
                Log($"SetMode Fehler: {ex.Message}");
            }
        }

        public void SetTX() => SendCommanderCommand("<command:5>CmdTX<parameters:0>");
        public void SetRX() => SendCommanderCommand("<command:5>CmdRX<parameters:0>");

        public string GetCurrentFrequencyRaw() => SendCommandWithReply("<command:11>CmdSendFreq<parameters:0>");
        public string GetCurrentModeRaw() => SendCommandWithReply("<command:11>CmdSendMode<parameters:0>");

        private string SendCommandWithReply(string command)
        {
            try
            {
                using (TcpClient client = new TcpClient())
                {
                    client.Connect(_host, _port);
                    using (NetworkStream stream = client.GetStream())
                    {
                        byte[] data = Encoding.ASCII.GetBytes(command);
                        stream.Write(data, 0, data.Length);
                        stream.Flush();

                        byte[] buffer = new byte[1024];
                        int bytesRead = stream.Read(buffer, 0, buffer.Length);
                        return Encoding.ASCII.GetString(buffer, 0, bytesRead);
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"TCP-Reply-Fehler: {ex.Message}");
                return string.Empty;
            }
        }

        // ==================== N1MM+ (UDP) ====================

        public void SetFrequencyN1MM(double freqMHz, string radioNr = "1")
        {
            try
            {
                double freqKHz = freqMHz * 1000.0;
                string freqStr = freqKHz.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);

                string xml = $@"<?xml version=""1.0"" encoding=""utf-8""?>
<radio_setfrequency>
    <app>DXRotator</app>
    <radionr>{radioNr}</radionr>
    <frequency>{freqStr}</frequency>
    <mousebutton>Left</mousebutton>
    <focusentry>0</focusentry>
</radio_setfrequency>";

                using (UdpClient udp = new UdpClient())
                {
                    byte[] data = Encoding.UTF8.GetBytes(xml);
                    udp.Send(data, data.Length, "127.0.0.1", _n1mmPort);
                }
                Log($"N1MM+ Frequenz gesendet → {freqStr} kHz");
            }
            catch (Exception ex)
            {
                Log($"N1MM+ SetFrequency Fehler: {ex.Message}");
            }
        }

        public void SetModeN1MM(string mode, string radioNr = "1")
        {
            try
            {
                string n1mmMode = MapToN1MMMode(mode);

                string xml = $@"<?xml version=""1.0"" encoding=""utf-8""?>
<radio>
  <sequence>1</sequence>
  <mode>{n1mmMode}</mode>
</radio>";

                using (UdpClient udp = new UdpClient())
                {
                    byte[] data = Encoding.UTF8.GetBytes(xml);
                    udp.Send(data, data.Length, "127.0.0.1", _n1mmPort);
                }
                Log($"N1MM+ Mode gesendet → {mode} → {n1mmMode}");
            }
            catch (Exception ex)
            {
                Log($"N1MM+ SetMode Fehler: {ex.Message}");
            }
        }

        private string MapToN1MMMode(string mode)
        {
            if (string.IsNullOrEmpty(mode)) return "SSB";
            string m = mode.ToUpper().Trim();

            if (m == "USB" || m == "LSB") return "SSB";
            if (m == "CW" || m == "CW-R") return "CW";
            if (m == "RTTY" || m == "RTTY-R") return "RTTY";
            if (m == "DATA-L" || m == "DATA-U") return "DIGITAL";

            return m.Contains("DATA") ? "DIGITAL" :
                   m.Contains("RTTY") ? "RTTY" :
                   m.Contains("CW") ? "CW" : "SSB";
        }

        // ==================== Tune ====================
        public void StartTune(double currentFreqMHz, string currentMode)
        {
            SetMode("FM");
            Thread.Sleep(200);
            SetTX();
            Log("Tune gestartet (TX + FM)");
        }

        public void StopTune(double savedFreqMHz, string savedMode)
        {
            SetRX();
            Thread.Sleep(200);
            SetFrequency(savedFreqMHz);
            Thread.Sleep(200);
            SetMode(savedMode);
            Log("Tune beendet");
        }
    }
}