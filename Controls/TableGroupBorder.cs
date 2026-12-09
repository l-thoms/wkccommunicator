using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json.Nodes;
using WkcCommunicator.Utils.Ui;
using WkcCommunicator.Types;
using WkcCommunicator.Utils.Protocol;

namespace WkcCommunicator.Controls
{
	public class TableGroupBorder : Border
	{
		private TableGroupBorder() { }
		public string? Name{ get; set; }
		public TableGroupType GroupType{ get; private set; }
		private AdapterManager Manager { get => AdapterManager.Current; }

		public TableGroupBorder(string? name, TableGroupType groupType)
		{
			Name = name;
			GroupType = groupType;
		}

		public async Task UpdateAsync()
		{
			if (Name == null || Manager.ConnectedDevice is not { } currentDevice) return;
			if (!await currentDevice.RequestQueue()) return;
			List<byte> commandList = [(byte)(GroupType == TableGroupType.Shortcut ? CommandType.ReadShortcutTable : CommandType.ReadSettingsTable)];
			byte[] nameByte = Encoding.UTF8.GetBytes(Name);
			commandList.AddRange(nameByte);
			try
			{
				byte[]? result = await Manager.SendCustomCommandAsync(commandList.ToArray());
				if (result != null && result.Length >= 1 && result[0] == 0)
				{
					byte[]? fetchResult = await Manager.GetCommandOutputAsync();

					if (fetchResult != null)
					{
						string fetchString = Encoding.UTF8.GetString(fetchResult);
						JsonNode? node;
						try
						{
							node = JsonNode.Parse(fetchString);
							if (node == null) return;
						}
						catch
						{
							return;
						}
						var group = Manager.ParseTableNode(node);
						if (group != null)
							Dispatcher.Dispatch(() => DeviceTableUi.ParseGroupToBorder(this, group, GroupType));
					}
				}
			}
			finally
			{
				currentDevice.ReleaseQueue();
			}
		}
	}
}
