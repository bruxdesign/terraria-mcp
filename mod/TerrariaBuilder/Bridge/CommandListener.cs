using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using TerrariaBuilder.Compat;

namespace TerrariaBuilder.Bridge
{
	// A tiny command server for the Terraria Builder MCP server.
	//
	// - Listens on 127.0.0.1 only, so nothing outside this PC can reach it.
	// - Protocol: one JSON object per line in, one JSON object per line out.
	//     request:  {"id": 1, "cmd": "ping", "args": {...}}
	//     response: {"id": 1, "ok": true, "result": ...}   or   {"id": 1, "ok": false, "error": "..."}
	// - Started in ListenerSystem.Load and stopped in ListenerSystem.Unload, so the port is
	//   released on every Build + Reload.
	internal static class CommandListener
	{
		public const int DefaultPort = 47821;
		public static int Port { get; private set; } = DefaultPort;

		private static readonly object Gate = new();
		private static readonly List<TcpClient> Clients = new();
		private static TcpListener _listener;
		private static Thread _acceptThread;
		private static volatile bool _stopping;

		public static bool IsRunning => _listener != null;
		public static string LastError { get; private set; }

		public static void Start(int port = DefaultPort)
		{
			Port = port;
			_stopping = false;
			LastError = null;

			try {
				var listener = new TcpListener(IPAddress.Loopback, Port);
				// Don't let another program share the port with us.
				listener.ExclusiveAddressUse = true;
				listener.Start();
				_listener = listener;
			}
			catch (SocketException e) {
				LastError = $"couldn't listen on 127.0.0.1:{Port} ({e.SocketErrorCode})";
				Host.LogError($"Command listener: {LastError}", e);
				return;
			}

			_acceptThread = new Thread(AcceptLoop) {
				IsBackground = true,
				Name = "TerrariaBuilder listener",
			};
			_acceptThread.Start();
			Host.LogInfo($"Command listener started on 127.0.0.1:{Port}");
		}

		public static void Stop()
		{
			_stopping = true;
			_acceptThread?.Join(TimeSpan.FromSeconds(2));

			try { _listener?.Stop(); }
			catch (Exception e) { Host.LogWarn("Command listener: error while stopping", e); }

			lock (Gate) {
				foreach (var client in Clients) {
					try { client.Close(); } catch { /* already closed */ }
				}
				Clients.Clear();
			}

			_listener = null;
			_acceptThread = null;
			Host.LogInfo("Command listener stopped");
		}

		private static void AcceptLoop()
		{
			// Polls instead of blocking in AcceptTcpClient, so stopping doesn't need to
			// throw an exception out of a blocked call.
			while (!_stopping) {
				if (!_listener.Pending()) {
					Thread.Sleep(20);
					continue;
				}

				TcpClient client = _listener.AcceptTcpClient();
				lock (Gate) Clients.Add(client);
				new Thread(() => HandleClient(client)) {
					IsBackground = true,
					Name = "TerrariaBuilder client",
				}.Start();
			}
		}

		private static void HandleClient(TcpClient client)
		{
			try {
				using var stream = client.GetStream();
				using var reader = new StreamReader(stream, new UTF8Encoding(false));
				using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };

				string line;
				while (!_stopping && (line = reader.ReadLine()) != null) {
					if (line.Length == 0)
						continue;
					writer.WriteLine(CommandRouter.Handle(line));
				}
			}
			catch (Exception) when (_stopping) {
				// shutting down
			}
			catch (IOException) {
				// client went away mid-request
			}
			catch (Exception e) {
				Host.LogWarn("Command listener: client error", e);
			}
			finally {
				lock (Gate) Clients.Remove(client);
				try { client.Close(); } catch { /* already closed */ }
			}
		}
	}
}
