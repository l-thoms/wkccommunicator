namespace WkcCommunicator
{
	/// <summary>
	/// The root container of the window. It holds nothing but the single page that draws the application
	/// (see RootPage): the destinations, the title bar and the state that selects them live there, so this
	/// class only exists because the platform host of the window is a shell.
	/// </summary>
	public partial class AppShell : Shell
	{
		public AppShell()
		{
			InitializeComponent();
		}
	}
}
