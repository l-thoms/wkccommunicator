namespace WkcCommunicator.Utils.Protocol
{
	/// <summary>
	/// Attribute and advertising identifiers of the WKC protocol.
	///
	/// The 16-bit set belongs to protocol 0.2 and older. Protocol 0.3 replaced it with the 128-bit set
	/// below (a specification-compliant UUID set) and stopped using the 0x3b1e appearance as its
	/// identification marker: a 0.3 device is recognised by <see cref="Service"/> being advertised,
	/// either as service data or in the 128-bit service UUID list.
	///
	/// A 0.3 device serves both sets; which one it uses **for the connection** is decided by the
	/// characteristic the authentication is written to (firmware <c>ble_client_service_set</c>). The
	/// handshake message has to match that choice: only the 128-bit characteristic carries the client
	/// version field. The client therefore picks the set from the advertised protocol version, falls
	/// back to the other set when the device disagrees, and remembers what it used.
	/// </summary>
	public static class ProtocolUuids
	{
		// 0.2 and older (16-bit, expanded to the Bluetooth base UUID by the platform)
		public static readonly Guid LegacyService = Guid.Parse("0000a000-0000-1000-8000-00805f9b34fb");

		/// <summary>Read: public key; write: authentication. Also carries the authentication response.</summary>
		public static readonly Guid LegacySecurity = Guid.Parse("0000a001-0000-1000-8000-00805f9b34fb");

		/// <summary>Commands in both directions; notifies on 0.2.</summary>
		public static readonly Guid LegacyCommand = Guid.Parse("0000a002-0000-1000-8000-00805f9b34fb");

		/// <summary>Reserved chat UUID of the 0.2 numbering; the firmware never served a chat characteristic there.</summary>
		public static readonly Guid LegacyChat = Guid.Parse("0000a003-0000-1000-8000-00805f9b34fb");

		// 0.3 and later (128-bit)
		/// <summary>The service and the advertising marker of a 0.3 device.</summary>
		public static readonly Guid Service = Guid.Parse("d80a299e-97fe-4d47-b85d-f7cb232f57d7");

		/// <summary>Read: public key; write: authentication. Also carries the authentication response.</summary>
		public static readonly Guid Security = Guid.Parse("3aef5b0f-1638-471f-97f9-a898e94e8855");

		/// <summary>Commands in both directions; indicates on 0.3.</summary>
		public static readonly Guid Command = Guid.Parse("0913290d-e7ba-4830-8252-b839386261d9");

		/// <summary>Chat channel of 0.3: read the public key, write chat frames, notifies the answer.</summary>
		public static readonly Guid Chat = Guid.Parse("2b3ffd95-6555-4538-b2a1-515bf682b0ba");

		/// <summary>
		/// True when the advertisement data of one record contains <paramref name="uuid"/>. The data is
		/// either one service data UUID (16 bytes) or a list of 128-bit service UUIDs, all in Bluetooth
		/// wire order (little endian), so the bytes are compared against the reversed UUID text.
		/// </summary>
		public static bool ContainsUuid(byte[]? data, Guid uuid)
		{
			if (data == null || data.Length < 16 || data.Length % 16 != 0)
				return false;

			string expected = uuid.ToString("N");
			for (int offset = 0; offset + 16 <= data.Length; offset += 16)
			{
				bool isMatch = true;
				for (int i = 0; i < 16 && isMatch; i++)
				{
					byte value = data[offset + i];
					int high = value >> 4, low = value & 0x0F;
					isMatch = HexDigit(high) == expected[(15 - i) * 2] && HexDigit(low) == expected[(15 - i) * 2 + 1];
				}

				if (isMatch)
					return true;
			}

			return false;

			static char HexDigit(int value) => (char)(value < 10 ? '0' + value : 'a' + value - 10);
		}
	}

}
