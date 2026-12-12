using Plugin.BLE.Abstractions.Contracts;
using System;
using System.Collections.Concurrent;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WkcCommunicator.Types
{
	public class WkcDeviceInfo
	{
		public string? Name { get; set; }
		public byte[]? Address { get; set; }
		public string? Owner { get; set; }
		public string? Character { get; set; }
		public string? Manufacturer { get; set; }
		public byte[]? ProtocolVersion { get; set; }
		public string? Model { get; set; }
		public string? PersonalSignature { get; set; }
		public byte[]? MinimalSupportedVersion { get; set; }
		public byte[]? BackgroundColor { get; set; }
		public string? BackgroundImageUrl { get; set; }
		public ChatStatus? ChatStatus { get; set; }
		public byte[]? Key { get; set; }
		public KeyType KeyType { get; set; }

		[JsonIgnore]
		public int Signal { get; set; } = 0;
		[JsonIgnore]
		public bool Appended { get; set; }

		/// <summary>
		/// True while an operation owns the link of this device (a connection, a verification or a
		/// message). A second operation on the same device is refused instead of being queued, so a
		/// double tap cannot send a message twice.
		/// </summary>
		[JsonIgnore]
		public bool IsBusy { get; set; }

		/// <summary>
		/// Use per-device TCS instead of AdapterManager side global one.
		/// </summary>
		[JsonIgnore]
		private readonly ConcurrentQueue<TaskCompletionSource<bool>> RequestTcs = new();

		/// <summary>How long a request waits for the queue before it gives up instead of hanging.</summary>
		private static readonly TimeSpan QueueTimeout = TimeSpan.FromSeconds(60);

		/// <summary>
		/// Which attribute set the device actually serves: set by the characteristic lookup, so the
		/// handshake message matches the characteristic it is written to. <c>null</c> until then.
		/// </summary>
		[JsonIgnore]
		public bool? UsesUuid128Set { get; set; }

		/// <summary>
		/// The timestamp of the last chat frame sent to this device. The device rejects a frame whose
		/// timestamp is older than the last accepted one, so the next one is always larger.
		/// </summary>
		[JsonIgnore]
		public long LastChatTimestamp { get; set; }

		[JsonIgnore]
		public IDevice? PhysicalDevice
		{
			get
			{
				var adapter = Plugin.BLE.CrossBluetoothLE.Current.Adapter;
				foreach (var d in adapter.ConnectedDevices)
				{
					var rawAddress = d.Id.ToByteArray().TakeLast(6).ToArray();
					if (Enumerable.SequenceEqual(rawAddress, Address ?? Array.Empty<byte>()))
						return d;
				}
				return null;
			}
		}

		public async Task<bool> RequestQueue()
		{
			TaskCompletionSource<bool> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
			RequestTcs.Enqueue(tcs);
			if (RequestTcs.Count == 1)
				return true;
			try
			{
				return await tcs.Task.WaitAsync(QueueTimeout);
			}
			catch (TimeoutException)
			{
				// A holder that never released (a hung operation or a bug) must not block the device forever.
				Debug.WriteLine($"The queue of {Name} stayed taken for {QueueTimeout.TotalSeconds}s");
				ClearRequest();
				return false;
			}
		}

		/// <summary>
		/// Cancels the operations that are waiting for this device, but keeps the one that is running:
		/// its holder releases the queue itself, so a cancel can never hand the queue to a second owner.
		/// </summary>
		public void ClearRequest()
		{
			if (!RequestTcs.TryDequeue(out TaskCompletionSource<bool>? holder))
				return;
			while (RequestTcs.TryDequeue(out TaskCompletionSource<bool>? waiter))
			{
				waiter.TrySetResult(false);
				Debug.WriteLine($"Remove Tcs: {RequestTcs.Count}");
			}
			RequestTcs.Enqueue(holder);
		}

		public void ReleaseQueue()
		{
			if (RequestTcs.TryDequeue(out _) && RequestTcs.TryPeek(out TaskCompletionSource<bool>? peek))
				peek.SetResult(true);
		}
	}
}
