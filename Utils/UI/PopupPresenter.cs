using System.Diagnostics;
using AndroidX.Activity;
using AndroidX.Fragment.App;
using Microsoft.Maui.Platform;
using WkcCommunicator.Platforms.Android;

namespace WkcCommunicator.Utils.Ui
{
	/// <summary>
	/// Shows and closes the popups of the app.
	///
	/// The popup is a dialog window of the platform (<see cref="NativePopupDialog"/>), not a page of the
	/// shell: its window fills the screen, holds a scrim of ours and the surface with the MAUI content, and
	/// everything the transition touches belongs to us. That is what makes the dim fade in step with the
	/// status bar, what lets a tap outside the popup close it, and what keeps a closed popup from staying on
	/// top of the app.
	/// </summary>
	public static class PopupPresenter
	{
		private const float CornerRadius = 24f;

		// The padding around the surface keeps the blur of its shadow inside the window.
		private const float ShadowInset = 12f;

		private static NativePopupDialog? s_dialog;
		private static Page? s_hostPage;

		/// <summary>Whether a popup is on screen (it may still be opening).</summary>
		public static bool IsOpen => s_dialog is not null;

		public static void ResetLease() => ReleaseState();

		/// <summary>Shows <paramref name="content"/> as a popup.</summary>
		/// <returns><c>false</c> when another popup is on screen, so the caller does nothing.</returns>
		public static Task<bool> ShowAsync(Page parent, View content)
		{
			// A popup that is still closing is dropped here: two windows would leave the old one on top, where
			// it takes every touch of the new popup.
			if (s_dialog is { IsClosing: true } closing)
			{
				closing.DismissNow();
				s_dialog = null;
			}

			if (s_dialog is not null)
				return Task.FromResult(false);

			try
			{
				IMauiContext? context = parent.Handler?.MauiContext
					?? (Application.Current?.Windows.FirstOrDefault()?.Handler?.MauiContext);

				if (context is null || Microsoft.Maui.ApplicationModel.Platform.CurrentActivity is not ComponentActivity activity)
				{
					return Task.FromResult(false);
				}

				View surface = CreateSurface(content);

				// The popup is not a child of the page (it lives in a dialog window of the activity in front):
				// its tree gets the colours that are on screen now in its own resources and follows the fade of
				// the active page while it is open.
				AppColors.AttachDetachedTree(surface);

				var platformView = surface.ToPlatform(context);

				var dialog = new NativePopupDialog { ContentView = platformView };

				// The caller waits for the popup the way it did with the toolkit: the task ends when the
				// window of the popup is gone.
				var dismissed = new TaskCompletionSource<bool>();

				dialog.CloseRequested += (_, _) => CloseAsync(s_dialog);
				dialog.Dismissed += (_, _) =>
				{
					if (ReferenceEquals(s_dialog, dialog))
						ReleaseState();
				};

				dialog.Dismissed += (_, _) => dismissed.TrySetResult(true);

				s_dialog = dialog;
				s_hostPage = parent;

				dialog.Show(activity.GetFragmentManager(), NativePopupDialog.Tag);

				return dismissed.Task;
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Showing the popup failed: {ex.Message}");
				ReleaseState();
				return Task.FromResult(false);
			}
		}

		/// <summary>
		/// Closes the popup that is on screen with its transition, for the back key. Returns <c>false</c>
		/// when no popup is open, so the window keeps its own behaviour then.
		/// </summary>
		public static bool CloseFromGesture()
		{
			if (s_dialog is null)
				return false;

			_ = CloseAsync(s_dialog);
			return true;
		}

		/// <summary>Closes the popup that is on screen, if there is one, and waits for it.</summary>
		public static async Task CloseAsync(NativePopupDialog? dialog)
		{
			if (dialog is null)
				return;

			if (ReferenceEquals(s_dialog, dialog))
				s_dialog = null;

			var dismissed = new TaskCompletionSource<bool>();
			void OnDismissed(object? sender, EventArgs e) => dismissed.TrySetResult(true);

			dialog.Dismissed += OnDismissed;

			try
			{
				dialog.AnimateOutAndDismiss();
				await dismissed.Task;
			}
			finally
			{
				dialog.Dismissed -= OnDismissed;
			}
		}

		public static Task CloseCurrentAsync() => CloseAsync(s_dialog);

		/// <summary>Drops the popup without its transition, for a navigation that takes over.</summary>
		public static Task AbandonAsync()
		{
			NativePopupDialog? dialog = s_dialog;
			s_dialog = null;
			s_hostPage = null;
			AppColors.ClearDetachedTrees();

			(dialog ?? NativePopupDialog.Current)?.DismissNow();
			return Task.CompletedTask;
		}

		/// <summary>Drops the popup when the app leaves the foreground.</summary>
		public static Task DismissForBackgroundAsync() => AbandonAsync();


		/// <summary>The rounded surface with its shadow, and the content inside it.</summary>
		private static View CreateSurface(View content)
		{
			var surface = new Border
			{
				StrokeThickness = 0,
				StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = CornerRadius },
				Content = content,
				HorizontalOptions = LayoutOptions.Center,
				VerticalOptions = LayoutOptions.Center,
				Margin = 12,

				// Shadow is disabled in the material 3 style
				Shadow = new Shadow
				{
					Brush = Brush.Black,
					Opacity = 0f,
					Offset = new Point(0, 4),
					Radius = 8,
				},
			};

			// The surface follows the scheme like every other container: it is created in code, so it binds the theme
			// key of the surface container instead of naming a colour.
			surface.SetDynamicResource(VisualElement.BackgroundColorProperty, "ThemeSurfaceContainer");

			// The window is filled by this grid, which centres the surface and leaves room for the shadow.
			return new Grid
			{
				Children = { surface },
				Padding = new Thickness(ShadowInset),
			};
		}

		private static void ReleaseState()
		{
			s_dialog = null;
			s_hostPage = null;
			AppColors.ClearDetachedTrees();
		}
	}
}
