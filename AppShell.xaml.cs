using System.Diagnostics;
using WkcCommunicator.Utils;

namespace WkcCommunicator
{
	public partial class AppShell : Shell
	{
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
