#nullable enable
using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NINA.Core.Utility;

namespace Duophd2tool {
    public class Phd2Client {
        private TcpClient? _client;
        private NetworkStream? _stream;
        private StreamReader? _reader;
        private CancellationTokenSource? _cts;
        private int _requestId = 1;

        public bool IsConnected => _client?.Connected == true;

        public async Task StartAsync(string host = "127.0.0.1", int port = 4400) {
            Stop();
            try {
                _cts = new CancellationTokenSource();
                _client = new TcpClient();
                await _client.ConnectAsync(host, port);
                _stream = _client.GetStream();
                _reader = new StreamReader(_stream, Encoding.UTF8, false, 4096, true);

                Logger.Info("Duophd2tool: persistent connection to PHD2 established");
                _ = Task.Run(() => ListenLoop(_cts.Token));
            } catch (Exception ex) {
                Logger.Error($"Duophd2tool: StartAsync failed – {ex.Message}");
                Stop();
                throw;
            }
        }

        private async Task ListenLoop(CancellationToken token) {
            try {
                while (!token.IsCancellationRequested && _reader != null) {
                    string? line = await _reader.ReadLineAsync(token);
                    // Drain events to keep the connection alive
                }
            } catch (OperationCanceledException) { } catch (Exception ex) {
                Logger.Error("Duophd2tool: ListenLoop error – " + ex.Message);
                Stop();
            }
        }

        public async Task SetExposureAsync(double seconds) {
            if (!IsConnected || _stream == null) {
                throw new InvalidOperationException("Not connected to PHD2");
            }

            int ms = Math.Max(100, (int)(seconds * 1000));
            int id = Interlocked.Increment(ref _requestId);

            string request = $"{{\"id\":{id},\"method\":\"set_exposure\",\"params\":[{ms}]}}\r\n";
            byte[] data = Encoding.UTF8.GetBytes(request);

            await _stream.WriteAsync(data, 0, data.Length);
            Logger.Info($"Duophd2tool: set_exposure {ms} ms ({seconds:0.###}s)  id={id}");
        }

        public void Stop() {
            try { _cts?.Cancel(); } catch { }
            try { _reader?.Dispose(); } catch { }
            try { _stream?.Close(); } catch { }
            try { _client?.Close(); } catch { }
            _client?.Dispose();

            _client = null;
            _stream = null;
            _reader = null;
            _cts = null;
        }
    }
}