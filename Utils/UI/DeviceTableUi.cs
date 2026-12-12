using System.Diagnostics;
using System.Text;
using WkcCommunicator.Controls;
using WkcCommunicator.Types;
using WkcCommunicator.Utils.Protocol;

namespace WkcCommunicator.Utils.Ui
{
	/// <summary>
	/// The table views of the app: it owns the group borders and item rows that are on screen, builds them
	/// from the parsed tables and keeps them up to date with the notifications of
	/// <see cref="AdapterManager"/>. The manager itself only speaks protocol and raises events; every view
	/// of a table is created, refreshed and dropped here.
	/// </summary>
	public static class DeviceTableUi
	{
		private static readonly TimeSpan ReloadDelay = TimeSpan.FromMilliseconds(250);

		private static readonly List<TableGroupBorder> ShortcutGroups = new();
		private static readonly List<TableGroupBorder> SettingsGroups = new();

		// One pending reload per table type (see RequestReload).
		private static readonly Dictionary<TableGroupType, CancellationTokenSource> ReloadDebounce = new();

		/// <summary>
		/// Raised when a table has to be loaded again (the device announced a whole table change). The page
		/// that shows the table answers by asking the device for it and calling
		/// <see cref="InsetTableToLayout"/>.
		/// </summary>
		public static event EventHandler<TableReloadEventArgs>? ReloadRequested;

		static DeviceTableUi()
		{
			AdapterManager manager = AdapterManager.Current;
			manager.TableReloadRequested += (_, e) => RequestReload(e.Type);
			manager.TableItemChanged += (_, e) => _ = RefreshItemAsync(e);
			manager.TableGroupChanged += (_, e) => _ = RefreshGroupAsync(e);
			manager.Disconnected += (_, _) => ClearAll();
		}

		/// <summary>Drops the tables of both kinds (a page that shows them is gone).</summary>
		public static void ClearAll()
		{
			Clear(TableGroupType.Shortcut);
			Clear(TableGroupType.Settings);
		}

		/// <summary>Drops the registry of one table. The views themselves belong to the page showing them.</summary>
		public static void Clear(TableGroupType type)
		{
			Groups(type).Clear();
		}

		/// <summary>
		/// Fills <paramref name="layout"/> with the groups of a table, replacing whatever it held of that kind
		/// before, and remembers the groups so a later notification can refresh them.
		/// </summary>
		public static void InsetTableToLayout(TableGroup[]? groups, Layout layout, TableGroupType type)
		{
			if (groups == null) return;

			// A reload that overlapped the clear can leave the previous table in the layout: drop it first so
			// the same groups can never be appended twice.
			for (int i = layout.Count - 1; i >= 0; i--)
			{
				if (layout[i] is not TableGroupBorder previousBorder || previousBorder.GroupType != type)
					continue;

				// Detach first: a disconnected view can no longer be removed from its layout (MAUI needs its
				// MauiContext, which dies with the handler) and the removal would throw.
				layout.RemoveAt(i);
				previousBorder.DisconnectHandlers();
			}

			List<TableGroupBorder> registered = Groups(type);

			foreach (var group in groups)
			{
				TableGroupBorder groupBorder = new TableGroupBorder(group.Name, type)
				{
					Margin = new Thickness(0),
					Padding = new Thickness(12),
					StrokeThickness = 0,
					StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle()
					{
						CornerRadius = 12
					},
				};
				// A group border is created after a theme change as well, and the scheme change rewrites this resource.
				groupBorder.SetDynamicResource(VisualElement.BackgroundColorProperty, "ThemeSurfaceContainer");

				ParseGroupToBorder(groupBorder, group, type);

				registered.Add(groupBorder);
				layout.Add(groupBorder);
			}
		}

		/// <summary>Fills one group border with the rows of <paramref name="group"/>.</summary>
		public static void ParseGroupToBorder(TableGroupBorder groupBorder, TableGroup group, TableGroupType type)
		{
			StackBase? stack = groupBorder.Content as StackBase;
			if (stack != null)
			{
				foreach (var control in stack)
					control.DisconnectHandlers();
				stack.Clear();
			}
			else
			{
				groupBorder.Content?.DisconnectHandlers();
				groupBorder.Content = stack = new VerticalStackLayout()
				{
					Spacing = 12
				};
			}

			Label groupTitle = new Label()
			{
				FontSize = Convert.ToDouble(new FontSizeConverter().ConvertFromString("Medium")),
				FontAttributes = FontAttributes.Bold,
				Text = group.DisplayName ?? Resources.AppResources.Table_UnnamedGroup
			};
			stack.Add(groupTitle);

			// The scheme of the app can change while it runs, so the title follows a dynamic resource instead of the
			// two static colours of a light and a dark palette.
			groupTitle.SetDynamicResource(Label.TextColorProperty, "ThemePrimary");

			if (group.Items != null)
				foreach (var item in group.Items)
				{
					if (item == null) continue;
					TableItemControl control = new TableItemControl(item, type);
					if (control.Name != null)
					{
						stack.Add(control);
					}
					else
					{
						control.DisconnectHandlers();
					}
				}
			groupBorder.Content = stack;
		}

		/// <summary>
		/// Coalesces whole table notifications into one reload. Pressing left and right on the device to change
		/// the language sends a notification per key press, and one reload per notification made the page
		/// append the table again while the previous load was still running.
		/// </summary>
		private static void RequestReload(TableGroupType type)
		{
			CancellationTokenSource cts = new();
			lock (ReloadDebounce)
			{
				if (ReloadDebounce.TryGetValue(type, out CancellationTokenSource? previous))
					previous.Cancel();

				ReloadDebounce[type] = cts;
			}

			_ = Task.Run(async () =>
			{
				try
				{
					await Task.Delay(ReloadDelay, cts.Token);
				}
				catch (OperationCanceledException)
				{
					return;
				}

				await MainThread.InvokeOnMainThreadAsync(() =>
				{
					lock (ReloadDebounce)
					{
						if (!ReloadDebounce.TryGetValue(type, out CancellationTokenSource? current) || !ReferenceEquals(current, cts))
							return;

						ReloadDebounce.Remove(type);
					}

					// Only the registry is dropped here. The views belong to the page that shows them, and a
					// view that is disconnected while it is still in a layout can no longer be removed from it
					// (its MauiContext dies with the handler), so detaching is left to that page.
					Clear(type);
					ReloadRequested?.Invoke(null, new TableReloadEventArgs(type));
				});
			});
		}

		/// <summary>Refreshes the rows that show the item the device changed.</summary>
		private static async Task RefreshItemAsync(TableItemChangedEventArgs e)
		{
			try
			{
				await MainThread.InvokeOnMainThreadAsync(async () =>
				{
					foreach (var control in Controls(e.Type))
					{
						if (control.Name == e.ItemName)
							await control.UpdateAsync();
					}
				});
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Refreshing a table item failed: {ex.Message}");
			}
		}

		/// <summary>Refreshes the group the device changed, or the whole table when it changed everything.</summary>
		private static async Task RefreshGroupAsync(TableGroupChangedEventArgs e)
		{
			try
			{
				if (string.IsNullOrEmpty(e.GroupName))
				{
					RequestReload(e.Type);
					return;
				}

				List<TableGroupBorder> groups = Groups(e.Type);

				await MainThread.InvokeOnMainThreadAsync(async () =>
				{
					foreach (TableGroupBorder group in groups.ToArray())
					{
						if (group.Name == e.GroupName)
							await group.UpdateAsync();
					}
				});
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Refreshing a table group failed: {ex.Message}");
			}
		}

		private static List<TableGroupBorder> Groups(TableGroupType type) =>
			type == TableGroupType.Settings ? SettingsGroups : ShortcutGroups;

		/// <summary>The rows of one table, or of both tables when <paramref name="type"/> is null.</summary>
		private static List<TableItemControl> Controls(TableGroupType? type)
		{
			List<TableItemControl> result = new();

			foreach (TableGroupBorder group in GroupsOf(type))
			{
				if (group.Content is not StackBase stack)
					continue;

				foreach (var control in stack)
				{
					if (control is TableItemControl item)
						result.Add(item);
				}
			}

			return result;
		}

		private static List<TableGroupBorder> GroupsOf(TableGroupType? type) => type switch
		{
			TableGroupType.Shortcut => ShortcutGroups,
			TableGroupType.Settings => SettingsGroups,
			_ => [.. ShortcutGroups, .. SettingsGroups],
		};
	}
}
