using System.Diagnostics;
using WkcCommunicator.Utils;

namespace WkcCommunicator
{
	public partial class AppShell : Shell
	{
		// Tab icons and their ligature: the selected tab is drawn filled, the others outlined.
		private (ShellContent Content, string Icon)[] TabIcons = Array.Empty<(ShellContent, string)>();
		private ShellContent? _appliedTabSelection;

		// Toolbar items taken off the shell while the full screen PreferencePage is open.
		private readonly List<ToolbarItem> HiddenToolbarItems = new();

		public PreferencePage PreferencePage { get; private set; } = new PreferencePage();
		public AppShell()
		{
			InitializeComponent();

			// Keeps the scroll position of the covered page: PreferencePage hides the tab bar, which
			// makes the page underneath taller and would leave it scrolled by the tab bar height.
			ScrollPositionKeeper.Attach(this);
			this.Navigated += AppShell_Navigated;

			// Icons are drawn from the icon font. The shell does not tint the toolbar icon, so it follows the
			// theme and is rendered again when the theme changes; the tab bar tints its own icons, so they are
			// drawn in one fixed colour and only the selected tab is filled.
			ApplyToolbarIcon();
			if (Application.Current != null)
				Application.Current.RequestedThemeChanged += (_, _) => ApplyToolbarIcon();

			TabIcons = new[]
			{
				(DiscoveryTab, "search"),
				(ChatTab, "chat"),
				(MyDeviceTab, "star"),
				(SettingsTab, "settings"),
			};
			ApplyTabIcons();
			PropertyChanged += (_, e) =>
			{
				if (e.PropertyName is nameof(CurrentItem) or nameof(CurrentState))
					ApplyTabIcons();
			};
		}

		private void ApplyToolbarIcon()
		{
			PreferenceToolbarItem.IconImageSource = IconsHelper.GetIcon("tune", size: 24, color: IconsHelper.ThemeIconColor);
		}

		/// <summary>
		/// Draws the selected tab filled and every other tab outlined. The bar tints its icons itself, so they
		/// are drawn in one fixed colour, and only the tabs whose state flipped receive a new image.
		/// </summary>
		private void ApplyTabIcons()
		{
			if (TabIcons.Length == 0)
				return;

			ShellContent? selected = CurrentItem?.CurrentItem?.CurrentItem;
			if (ReferenceEquals(selected, _appliedTabSelection))
				return;

			_appliedTabSelection = selected;
			foreach ((ShellContent content, string icon) in TabIcons)
			{
				ImageSource? source = IconsHelper.GetIcon(icon, size: 24, fill: ReferenceEquals(content, selected), color: Colors.Black);
				if (!ReferenceEquals(content.Icon, source))
					content.Icon = source;
			}
		}

		private async void ToolbarItem_Clicked(object sender, EventArgs e)
		{
			// PreferencePage declares Shell.TabBarIsVisible="False", so pushing it replaces the whole
			// screen instead of staying above the selected tab. Guard the push because the toolbar
			// lives on the Shell itself and therefore stays reachable on PreferencePage as well.
			if (CurrentPage is PreferencePage)
				return;

			ScrollPositionKeeper.Capture(CurrentPage);
			HideToolbarItems();
			await this.Navigation.PushAsync(PreferencePage);
		}

		/// <summary>
		/// Takes the shell toolbar items off the shell, for example while PreferencePage is open.
		/// </summary>
		private void HideToolbarItems()
		{
			HiddenToolbarItems.AddRange(ToolbarItems);
			ToolbarItems.Clear();
		}

		/// <summary>
		/// Puts the toolbar items back, for example when PreferencePage is navigated from.
		/// </summary>
		public void RevealToolbarItems()
		{
			foreach (var toolbarItem in HiddenToolbarItems.ToArray())
			{
				if (!ToolbarItems.Contains(toolbarItem))
					ToolbarItems.Add(toolbarItem);

				HiddenToolbarItems.Remove(toolbarItem);
			}
		}

		private void AppShell_Navigated(object? sender, ShellNavigatedEventArgs e)
		{
			if (Navigation.NavigationStack.Count > 1)
				HideToolbarItems();
			else
				RevealToolbarItems();
		}
	}
}
