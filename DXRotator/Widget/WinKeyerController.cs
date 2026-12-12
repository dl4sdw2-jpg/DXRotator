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
using System.Collections.Concurrent;
using System.IO.Ports;
using System.Threading;
using System.Threading.Tasks;

namespace DXRotator.Widget
{
    public enum CwCommandType
    {
        Text,
        DirectCW,
        SetSpeed,
        Raw,
        FunctionKey
    }

    public class CwCommand
    {
        public CwCommandType Type { get; }
        public string Text { get; }
        public int Value { get; }
        public byte[] RawData { get; }

        private CwCommand(CwCommandType type, string text = null, int value = 0, byte[] raw = null)
        {
            Type = type;
            Text = text;
            Value = value;
            RawData = raw;
        }

        public static CwCommand TextCommand(string text) => new CwCommand(CwCommandType.Text, text);
        public static CwCommand DirectCWCommand(string text) => new CwCommand(CwCommandType.DirectCW, text);
        public static CwCommand SpeedCommand(int wpm) => new CwCommand(CwCommandType.SetSpeed, value: wpm);
        public static CwCommand RawCommand(byte[] data) => new CwCommand(CwCommandType.Raw, raw: data);
        public static CwCommand FunctionKeyCommand(int fKey) => new CwCommand(CwCommandType.FunctionKey, value: fKey);
    }

    public class WinKeyerController : IDisposable
    {
        private SerialPort _serialPort;
        private readonly BlockingCollection<CwCommand> _commandQueue = new BlockingCollection<CwCommand>();
        private CancellationTokenSource _cts;
        private Task _workerTask;
        private readonly object _lock = new object();
        private bool _isDisposed;

        public string PortName { get; private set; }
        public int Wpm { get; private set; } = 24;

        public bool IsConnected => _serialPort?.IsOpen == true;
        public bool IsBusy => _commandQueue.Count > 0;
        public int QueueLength => _commandQueue.Count;

        public event EventHandler<string> LogMessage;
        public event EventHandler<bool> ConnectionChanged;
        public event EventHandler<int> QueueLengthChanged;

        public WinKeyerController() { }

        public void SetPort(string portName)
        {
            lock (_lock)
            {
                if (IsConnected) Close();
                PortName = portName?.Trim().ToUpper() ?? "COM4";
            }
        }

        public bool Open()
        {
            lock (_lock)
            {
                try
                {
                    if (IsConnected) Close();

                    if (string.IsNullOrWhiteSpace(PortName))
                    {
                        Log("Kein COM-Port konfiguriert.");
                        return false;
                    }

                    // WinKeyer standard: 1200 baud, 8 data bits, no parity, 2 stop bits
                    _serialPort = new SerialPort(PortName, 1200, Parity.None, 8, StopBits.Two)
                    {
                        Handshake = Handshake.None,
                        DtrEnable = true,
                        RtsEnable = true,
                        WriteTimeout = 500
                    };

                    _serialPort.Open();

                    // 1. Start the worker so it can process commands right away
                    _cts = new CancellationTokenSource();
                    _workerTask = Task.Run(() => WorkerLoop(_cts.Token));

                    // 2. Initialize the WinKeyer (now cleanly through the queue)
                    InitializeWinKeyer();

                    OnConnectionChanged(true);
                    Log($"WinKeyer verbunden auf {PortName}");
                    return true;
                }
                catch (Exception ex)
                {
                    Log($"Fehler beim Öffnen von {PortName}: {ex.Message}");
                    Close();
                    return false;
                }
            }
        }

        public void Close()
        {
            lock (_lock)
            {
                if (_cts != null && !_cts.IsCancellationRequested)
                {
                    _cts.Cancel();
                }

                // Make sure the worker thread has ended before the port is closed
                if (_workerTask != null)
                {
                    try { _workerTask.Wait(500); } catch { }
                    _workerTask = null;
                }

                try
                {
                    if (_serialPort?.IsOpen == true)
                    {
                        // Send a buffer clear (0x04) straight to the port, bypassing the queue
                        WriteToSerial(new byte[] { 0x04 });
                        Thread.Sleep(50);
                        _serialPort.Close();
                    }
                }
                catch { }
                finally
                {
                    _serialPort?.Dispose();
                    _serialPort = null;
                }

                // Drain the queue
                while (_commandQueue.TryTake(out _)) { }
                QueueLengthChanged?.Invoke(this, 0);

                _cts?.Dispose();
                _cts = null;

                OnConnectionChanged(false);
                Log("WinKeyer getrennt.");
            }
        }
        private void InitializeWinKeyer()
        {
            // 1. Give the Arduino time to skip the bootloader after the auto-reset
            Thread.Sleep(600);

            // 2. Clone-friendly reset / host open
            // Many K3NG versions listen in standard ASCII mode.
            // We send a buffer clear (0x04) to clean the line.
            WriteToSerial(new byte[] { 0x04 });
            Thread.Sleep(50);

            // Set the initial speed
            ProcessSpeedCommand(Wpm);
        }

        private void WorkerLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    // Blocks until an item is available or the operation is cancelled
                    if (_commandQueue.TryTake(out CwCommand cmd, Timeout.Infinite, token))
                    {
                        ProcessCommand(cmd);
                        QueueLengthChanged?.Invoke(this, _commandQueue.Count);
                    }
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    Log($"Worker-Fehler: {ex.Message}");
                }
            }
        }

        private void ProcessCommand(CwCommand cmd)
        {
            if (!IsConnected) return;

            try
            {
                switch (cmd.Type)
                {
                    case CwCommandType.Text:
                        ProcessTextInternal(cmd.Text);
                        break;
                    case CwCommandType.DirectCW:
                        ProcessDirectInternal(cmd.Text);
                        break;
                    case CwCommandType.SetSpeed:
                        ProcessSpeedCommand(cmd.Value);
                        break;
                    case CwCommandType.Raw:
                        WriteToSerial(cmd.RawData);
                        break;
                    case CwCommandType.FunctionKey:
                        Log($"Funktionstaste F{cmd.Value} verarbeitet.");
                        // WinKeyer-specific function key code could go here (e.g. 0x01 for a standalone message)
                        break;
                }
            }
            catch (Exception ex)
            {
                Log($"Fehler bei Befehl {cmd.Type}: {ex.Message}");
            }
        }

        // --- PUBLIC API (only enqueues commands) ---

        public void SendText(string text)
        {
            if (!string.IsNullOrWhiteSpace(text))
                _commandQueue.Add(CwCommand.TextCommand(text.ToUpper() + " ")); // WK usually prefers upper case
        }

        public void SendDirectCW(string text)
        {
            if (!string.IsNullOrWhiteSpace(text))
                _commandQueue.Add(CwCommand.DirectCWCommand(text));
        }

        public void SetSpeed(int wpm)
        {
            Wpm = MathExtensions.Clamp(wpm, 5, 99);
            _commandQueue.Add(CwCommand.SpeedCommand(Wpm));
        }

        public void SendRaw(byte[] data)
        {
            if (data != null && data.Length > 0)
                _commandQueue.Add(CwCommand.RawCommand(data));
        }

        public void SendFunctionKey(int fKeyNumber)
        {
            if (fKeyNumber >= 1 && fKeyNumber <= 12)
                _commandQueue.Add(CwCommand.FunctionKeyCommand(fKeyNumber));
        }

        // --- INTERNAL PROCESSING (runs entirely on the worker thread) ---

        private void ProcessTextInternal(string text)
        {
            // Plain text in WK mode is simply sent as raw ASCII
            byte[] bytes = System.Text.Encoding.ASCII.GetBytes(text);
            WriteToSerial(bytes);
        }
        private void ProcessDirectInternal(string text)
        {
            // If 0x0B misbehaves on clones, the text is simply sent as plain ASCII.
            // This avoids the generation of question marks.
            byte[] bytes = System.Text.Encoding.ASCII.GetBytes(text.ToUpper());
            WriteToSerial(bytes);
        }

        private void ProcessSpeedCommand(int wpm)
        {
            // 0x02 followed by the WPM value (command mode)
            WriteToSerial(new byte[] { 0x02, (byte)wpm });
        }

        /// <summary>
        /// THE KEY METHOD: physically writes the bytes to the port.
        /// </summary>
        private void WriteToSerial(byte[] data)
        {
            if (_serialPort?.IsOpen == true && data != null && data.Length > 0)
            {
                _serialPort.Write(data, 0, data.Length);
            }
        }

        private void Log(string message) => LogMessage?.Invoke(this, message);
        private void OnConnectionChanged(bool connected) => ConnectionChanged?.Invoke(this, connected);

        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;

            Close();
            _commandQueue?.Dispose();
        }

        public void AbortTransmission()
        {
            lock (_lock)
            {
                if (!IsConnected) return;

                try
                {
                   Log("Abbruch ausgelöst: Bereinige Sende-Warteschlange...");

                    // 1. Drain the queue completely (step 1: software stop)
                    // Remove everything that has not been handed over to the COM port yet
                    while (_commandQueue.TryTake(out _)) { }
                    QueueLengthChanged?.Invoke(this, 0);

                    // 2. Push the physical hardware abort (clear buffer) directly to the port
                    // We deliberately bypass the worker thread here to gain maximum speed.
                    // 0x0A flushes everything the WinKeyer/K3NG chip has already buffered.
                    WriteToSerial(new byte[] { 0x0A });

                    // Optional clone safety kick (prevents hangs on some Arduino firmwares)
                    if (_serialPort != null)
                    {
                        _serialPort.DiscardOutBuffer(); // Clear the Windows send buffer

                        // Briefly toggling RTS softly resets the serial interface of the K3NG
                        // without restarting the whole Arduino
                        _serialPort.RtsEnable = false;
                        Thread.Sleep(5);
                        _serialPort.RtsEnable = true;
                    }

                    Log("CW-Aussendung erfolgreich und sofort abgebrochen.");
                }
                catch (Exception ex)
                {
                    Log($"Fehler bei AbortTransmission: {ex.Message}");
                }
            }
        }
        /// <summary>
        /// Reads the current speed from the WinKeyer
        /// </summary>
        public int GetSpeed()
        {
            if (!IsConnected) return 0;

            try
            {
                // WinKeyer / K3NG protocol: request the speed with 0x05 (status request)
                // Some clones answer with the current WPM value
                lock (_lock)
                {
                    // Send status request
                    WriteToSerial(new byte[] { 0x05 });

                    // Short delay to allow the answer
                    Thread.Sleep(50);

                    // Read the answer (if available)
                    if (_serialPort.BytesToRead > 0)
                    {
                        byte[] buffer = new byte[16];
                        int bytesRead = _serialPort.Read(buffer, 0, Math.Min(buffer.Length, _serialPort.BytesToRead));

                        if (bytesRead > 0)
                        {
                            // The first byte usually is the current speed
                            int speed = buffer[0];
                            if (speed >= 5 && speed <= 99)
                            {
                                Wpm = speed;
                                return speed;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"Fehler beim Auslesen der Geschwindigkeit: {ex.Message}");
            }

            // Fallback: return the current internal value
            return Wpm;
        }

        /// <summary>
        /// Stores the current configuration (including speed) in the EEPROM of the WinKeyer (K3NG/Arduino)
        /// </summary>
        public void SaveSettings()
        {
            if (!IsConnected) return;

            try
            {
                // K3NG WinKeyer clone save command: usually 0x0C or 0x1B + 'S'
                // Try the standard first:
                WriteToSerial(new byte[] { 0x0C });           // Save to EEPROM (commonly used)

                Thread.Sleep(100);

                // Alternative for some versions:

                Log("WinKeyer-Einstellungen (Speed) gespeichert.");
            }
            catch (Exception ex)
            {
                Log($"Fehler beim Speichern der WinKeyer-Einstellungen: {ex.Message}");
            }
        }
        public static class MathExtensions
        {
            public static int Clamp(int value, int min, int max)
            {
                if (value < min) return min;
                if (value > max) return max;
                return value;
            }
        }
    }
}
