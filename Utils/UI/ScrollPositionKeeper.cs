namespace WkcCommunicator.Utils.Ui;

/// <summary>
/// Keeps the scroll position of the page that a full screen Shell page covers.
///
/// A page that sets <c>Shell.TabBarIsVisible="False"</c> (PreferencePage) is shown without the tab
/// bar, so the page underneath gets taller while it is hidden. Its <see cref="ScrollView"/> clamps
/// the offset to the new bounds, and when the page comes back it is scrolled up by the height of the
/// tab bar. The offsets are captured right before the navigation starts and restored once the scroll
/// view has its original height again.
///
/// Attached once from <see cref="AppShell"/>; no page has to implement anything for this.
/// </summary>
internal static class ScrollPositionKeeper
{
	private const double Tolerance = 0.5;
	private const int RestoreAttempts = 5;
	private static readonly TimeSpan RestoreRetryDelay = TimeSpan.FromMilliseconds(20);

	private static readonly List<PendingRestore> Pending = new();

	/// <summary>Watches the shell for navigation that is about to cover the current page.</summary>
	public static void Attach(Shell shell) => shell.Navigating += (_, _) => CaptureCurrentPage(shell);

	/// <summary>
	/// Remembers where every scroll view of <paramref name="page"/> is right now. Called before a
	/// navigation that can change the height of the page (pushing a full screen page).
	/// </summary>
	public static void Capture(Page? page)
	{
		if (page is null)
			return;

		// Anything captured earlier for this page describes a stale position.
		Pending.RemoveAll(pending => pending.Page == page);

		foreach (var scrollView in FindScrollViews(page))
		{
			var restore = new PendingRestore(page, scrollView, scrollView.ScrollX, scrollView.ScrollY, scrollView.Height);
			restore.SizeChangedHandler = (_, _) => RestoreWhenBackToHeight(restore);
			scrollView.SizeChanged += restore.SizeChangedHandler;
			Pending.Add(restore);
		}
	}

	private static void CaptureCurrentPage(Shell shell)
	{
		if (shell.CurrentPage is { } page)
			Capture(page);
	}

	private static void RestoreWhenBackToHeight(PendingRestore restore)
	{
		// While the tab bar is hidden the page is taller; wait until it has its original height back.
		if (Math.Abs(restore.View.Height - restore.Height) > Tolerance)
			return;

		if (restore.SizeChangedHandler is not null)
			restore.View.SizeChanged -= restore.SizeChangedHandler;

		Pending.Remove(restore);

		// The layout pass that gave the scroll view its height back has not necessarily reached the
		// platform view yet, and until it has, scrolling is clamped to the shortened range, so the
		// restore is retried until the offset sticks.
		ScheduleRestore(restore, RestoreAttempts);
	}

	private static void ScheduleRestore(PendingRestore restore, int attemptsLeft)
	{
		void Attempt()
		{
			if (Math.Abs(restore.View.ScrollY - restore.Y) <= Tolerance)
				return;

			_ = restore.View.ScrollToAsync(restore.X, restore.Y, animated: false);

			if (attemptsLeft > 1)
				ScheduleRestore(restore, attemptsLeft - 1);
		}

		if (restore.View.Dispatcher is { } dispatcher)
			dispatcher.DispatchDelayed(RestoreRetryDelay, Attempt);
		else
			Attempt();
	}

	private static IEnumerable<ScrollView> FindScrollViews(IVisualTreeElement parent)
	{
		foreach (var child in parent.GetVisualChildren())
		{
			if (child is ScrollView scrollView)
				yield return scrollView;

			foreach (var nested in FindScrollViews(child))
				yield return nested;
		}
	}

	private sealed class PendingRestore
	{
		public PendingRestore(Page page, ScrollView view, double x, double y, double height)
		{
			Page = page;
			View = view;
			X = x;
			Y = y;
			Height = height;
		}

		public Page Page { get; }
		public ScrollView View { get; }
		public double X { get; }
		public double Y { get; }
		public double Height { get; }
		public EventHandler? SizeChangedHandler { get; set; }
	}
}
