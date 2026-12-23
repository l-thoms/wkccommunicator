#if ANDROID
using System.Reflection;
using System.Runtime.CompilerServices;
using Android.Content.Res;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
using AColor = Android.Graphics.Color;

namespace WkcCommunicator.Controls
{
	/// <summary>
	/// The widgets that paint themselves from the Android theme resources instead of from a MAUI property: the box
	/// and the cursor of a text field, the tint and the halo of a switch, and the list of a picker.
	///
	/// A compiled theme resource cannot change while the app runs, so these are painted here from
	/// <see cref="Utils.Ui.AppColors"/> and repainted on every frame of a scheme change. The colours are applied by
	/// real handlers, not by a mapping: a mapping with a key of its own is never invoked for a property update.
	/// </summary>
	public static class ThemedHandlers
	{
		private static readonly List<WeakReference<Android.Views.View>> Views = new();
		private static readonly object Gate = new();
		private static bool _subscribed;
		private static WeakReference<Android.Views.View>? _overlayRoot;
		private static readonly ConditionalWeakTable<Android.Views.View, object> AttachHooks = new();
		private static readonly ConditionalWeakTable<Android.Views.View, object> UnaccentedButtons = new();
		private static readonly ConditionalWeakTable<Android.Views.View, ButtonPaintState> ButtonPaints = new();

		private sealed class ButtonPaintState
		{
			public RippleDrawable? Ripple;
			public int RippleColor = -1;
			public GradientDrawable? StateLayer;
			public int StateLayerColor = -1;
		}

		/// <summary>
		/// The root view of the dialog or popup window that is on screen in the activity in front (the app's own
		/// popups are windows of their own, so their widgets have to be repainted with the activity as well).
		/// </summary>
		internal static void SetOverlayRoot(Android.Views.View? root) =>
			_overlayRoot = root is null ? null : new WeakReference<Android.Views.View>(root);

		/// <summary>
		/// Radio buttons and check boxes keep a mapper: MAUI writes their platform tint from the Color property of
		/// the control, which this project cannot replace, so the tint of the scheme has to be written afterwards.
		/// </summary>
		public static void AttachSelectionControls(IMauiHandlersCollection handlers)
		{
			RadioButtonHandler.Mapper.AppendToMapping("WkcSelection", (handler, view) =>
			{
				if (handler.PlatformView is Android.Views.View platformView)
					Track(platformView);
			});

			CheckBoxHandler.Mapper.AppendToMapping("WkcSelection", (handler, view) =>
			{
				if (handler.PlatformView is Android.Views.View platformView)
					Track(platformView);
			});

			// The ripple of a button is a drawable that keeps the colours resolved when it was built: a
			// scheme change has to write the ripple colour again, like the other themed platform views.
			ButtonHandler.Mapper.AppendToMapping("WkcButton", (handler, view) =>
			{
				if (handler.PlatformView is Android.Views.View platformView)
					Track(platformView);
			});
		}
		/// <summary>Keeps one platform view in step with the colour scheme.</summary>
		internal static void Track(Android.Views.View view)
		{
			lock (Gate)
			{
				if (!_subscribed)
				{
					_subscribed = true;
					Utils.Ui.AppColors.Changed += OnColorsChanged;
				}

				bool found = false;

				for (int i = Views.Count - 1; i >= 0; i--)
				{
					if (!Views[i].TryGetTarget(out var target))
					{
						Views.RemoveAt(i);
						continue;
					}

					if (ReferenceEquals(target, view))
						found = true;
				}

				if (!found)
					Views.Add(new WeakReference<Android.Views.View>(view));
			}

			// A destination of the main page (and its entries, editor and buttons) leaves and enters the
			// window whenever another destination is selected. While it is detached its colours cannot be
			// written, so the current scheme has to be applied again when it is attached once more.
			if (!AttachHooks.TryGetValue(view, out _))
			{
				AttachHooks.Add(view, new object());
				view.AddOnAttachStateChangeListener(AttachListener.Instance);
			}

			// A mapping of the framework may assign the background of a text field after the handler is connected, so
			// the box is painted once more after the layout, when nothing else touches the view any more.
			Apply(view);
			view.Post(() => Apply(view));

			// MAUI creates the field with FocusableInTouchMode off: in touch mode a tap only clicked it and never
			// moved the focus to it, so the keyboard did not open and the text could not be edited. A field is
			// operated by touch, so it has to take the focus that way.
			if (view is EditText edit)
			{
				edit.Focusable = true;
				edit.FocusableInTouchMode = true;
			}
		}

		private static void OnColorsChanged(object? sender, EventArgs e)
		{
			List<Android.Views.View> views = new();

			lock (Gate)
			{
				for (int i = Views.Count - 1; i >= 0; i--)
				{
					if (!Views[i].TryGetTarget(out var target))
					{
						Views.RemoveAt(i);
						continue;
					}

					// Keep living views that are only detached for the moment: a destination of the main
					// page is shown again when its tab is selected, and it then uses the same handlers.
					if (target.IsAttachedToWindow)
						views.Add(target);
				}
			}

			foreach (var view in views)
			{
				// The widgets of a covered activity keep their colours until the activity comes to the front
				// again (it then gets one repaint with the target colours); repainting them on every frame of a
				// fade of another activity would only cost time on the UI thread.
				if (!IsInActiveActivity(view))
					continue;

				Apply(view);
			}
		}

		private sealed class AttachListener : Java.Lang.Object, Android.Views.View.IOnAttachStateChangeListener
		{
			public static readonly AttachListener Instance = new();

			private AttachListener()
			{
			}

			public void OnViewAttachedToWindow(Android.Views.View? view)
			{
				if (view is null || !IsInActiveActivity(view))
					return;

				Apply(view);
			}

			public void OnViewDetachedFromWindow(Android.Views.View? view)
			{
			}
		}

		/// <summary>Whether <paramref name="view"/> belongs to the window that is in front.</summary>
		internal static bool IsInActiveActivity(Android.Views.View view)
		{
			Android.App.Activity? active = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity;

			if (active is null)
				return true;

			// The page of a page host is created with the context of the application (which is the context of the
			// main activity), so the activity of the context does not say which window the widget is in. The
			// window it is attached to does. Its WindowToken identifies that window; the view tree is also
			// checked because a MAUI view is wrapped in a platform WrapperView, so its RootView is not the
			// DecorView of the window.
			Android.Views.View? decor = active.Window?.DecorView;

			if (decor is not null && IsInWindow(view, decor))
				return true;

			// The page becomes active before the platform reports its activity as resumed (MainActivity.OnResume
			// raises the colour change while Platform.CurrentActivity still names the page host that is being
			// left). The window of the active page is therefore the second authority for the window in front.
			if (Utils.Ui.AppColors.ActivePage?.Handler?.PlatformView is Android.Views.View activePageView
				&& IsInWindow(view, activePageView))
				return true;

			if (_overlayRoot is not null
				&& _overlayRoot.TryGetTarget(out Android.Views.View? overlay)
				&& overlay is not null
				&& IsInWindow(view, overlay))
				return true;

			Android.Content.Context? context = view.Context;

			while (context is Android.Content.ContextWrapper wrapper && context is not Android.App.Activity)
				context = wrapper.BaseContext;

			return context is null || ReferenceEquals(context, active);
		}

		private static bool IsInWindow(Android.Views.View view, Android.Views.View windowRoot)
		{
			Android.OS.IBinder? token = view.WindowToken;
			Android.OS.IBinder? windowToken = windowRoot.WindowToken;

			if (token is not null && windowToken is not null && token.Equals(windowToken))
				return true;

			for (Android.Views.View? current = view; current is not null; current = current.Parent as Android.Views.View)
			{
				if (ReferenceEquals(current, windowRoot))
					return true;
			}

			return false;
		}

		private static void Apply(Android.Views.View view)
		{
			bool dark = Utils.Ui.AppColors.IsDarkMode;

			switch (view)
			{
				case Google.Android.Material.Button.MaterialButton button:
					ApplyButton(button, dark);
					break;

				case CompoundButton compoundButton:
					ApplyCompoundButton(compoundButton, dark);
					break;

				case EditText edit:
					ApplyTextField(edit, dark);
					break;
			}
		}

		/// <summary>
		/// A button draws its ripple in a <see cref="RippleDrawable"/> (or in the foreground state layer of
		/// <see cref="UnaccentedButton"/>), whose colours do not follow a scheme change by themselves. Write
		/// the colours of the scheme on every change, like the other widgets of the app.
		/// </summary>
		private static void ApplyButton(Android.Views.View view, bool dark)
		{
			ButtonPaintState state = ButtonPaints.GetValue(view, static _ => new ButtonPaintState());

			if (UnaccentedButtons.TryGetValue(view, out _))
			{
				int stateLayerColor = NeutralStateLayerColor(dark);

				if (view.Foreground is GradientDrawable stateLayer
					&& (!ReferenceEquals(state.StateLayer, stateLayer) || state.StateLayerColor != stateLayerColor))
				{
					stateLayer.SetColor(stateLayerColor);
					state.StateLayer = stateLayer;
					state.StateLayerColor = stateLayerColor;
					view.Invalidate();
				}

				ApplyRippleColor(view, state, stateLayerColor);
				return;
			}

			// A filled Material button ripples with the colour on its container (colorOnPrimary) at the
			// pressed state layer opacity of Material 3.
			ApplyRippleColor(view, state, WithAlpha(Utils.Ui.AppColors.OnPrimary(dark), 0.10f));
		}

		internal static void MarkUnaccentedButton(Android.Views.View view)
		{
			if (!UnaccentedButtons.TryGetValue(view, out _))
				UnaccentedButtons.Add(view, new object());
		}

		private static void ApplyRippleColor(Android.Views.View view, ButtonPaintState state, int color)
		{
			if (view.Background is not RippleDrawable ripple)
				return;

			if (ReferenceEquals(state.Ripple, ripple) && state.RippleColor == color)
				return;

			ripple.SetColor(ColorStateList.ValueOf(new AColor(color)));
			ripple.InvalidateSelf();
			state.Ripple = ripple;
			state.RippleColor = color;
		}

		/// <summary>The neutral state layer of the theme: on-surface at twelve percent.</summary>
		internal static int NeutralStateLayerColor(bool dark) =>
			WithAlpha(Utils.Ui.AppColors.OnSurface(dark), 32f / 255f);

		/// <summary>The Material 3 outlined text field: box, text, hint, cursor, selection handles and highlight.</summary>
		internal static void ApplyTextField(EditText edit, bool dark)
		{
			Microsoft.Maui.Graphics.Color onSurface = Utils.Ui.AppColors.OnSurface(dark);
			Microsoft.Maui.Graphics.Color onSurfaceVariant = Utils.Ui.AppColors.OnSurfaceVariant(dark);
			Microsoft.Maui.Graphics.Color primary = Utils.Ui.AppColors.Primary(dark);
			Microsoft.Maui.Graphics.Color outline = Utils.Ui.AppColors.Outline(dark);

			edit.SetTextColor(onSurface.ToPlatform());
			edit.SetHintTextColor(WithAlpha(onSurfaceVariant, 0.7f));
			edit.SetHighlightColor(WithAlpha(primary, 0.24f));

			AColor primaryView = primary.ToPlatform();
			AColor outlineView = outline.ToPlatform();

			if (OperatingSystem.IsAndroidVersionAtLeast(29))
			{
				// The cursor and the two selection handles (the teardrop under the cursor is a handle of its own).
				// These drawables can share their constant state with the theme resources: tint a private
				// copy and assign it back, or the copy that the platform creates from the resource when
				// the handle is shown keeps the colour of the theme the field was built with.
				if (edit.TextCursorDrawable is { } cursorDrawable)
				{
					Drawable tinted = cursorDrawable.Mutate();
					tinted.SetTint(primaryView);
					edit.TextCursorDrawable = tinted;
				}

				if (edit.TextSelectHandle is { } selectHandle)
				{
					Drawable tinted = selectHandle.Mutate();
					tinted.SetTint(primaryView);
					edit.TextSelectHandle = tinted;
				}

				if (edit.TextSelectHandleLeft is { } selectHandleLeft)
				{
					Drawable tinted = selectHandleLeft.Mutate();
					tinted.SetTint(primaryView);
					edit.TextSelectHandleLeft = tinted;
				}

				if (edit.TextSelectHandleRight is { } selectHandleRight)
				{
					Drawable tinted = selectHandleRight.Mutate();
					tinted.SetTint(primaryView);
					edit.TextSelectHandleRight = tinted;
				}
			}

			float density = edit.Resources?.DisplayMetrics?.Density ?? 1;
			edit.Background = OutlinedBox(primaryView, outlineView, density);
			edit.BackgroundTintList = null;

			int horizontal = (int)Math.Round(16 * density);
			int vertical = (int)Math.Round(12 * density);

			if (edit.PaddingLeft != horizontal || edit.PaddingTop != vertical)
				edit.SetPadding(horizontal, vertical, horizontal, vertical);
		}

		/// <summary>The box of a Material 3 field: 1dp outline at rest, 2dp primary while it has focus.</summary>
		internal static Drawable OutlinedBox(AColor primary, AColor outline, float density)
		{
			StateListDrawable states = new();
			states.AddState([Android.Resource.Attribute.StateFocused], Box(primary, 2 * density, 3 * density));
			states.AddState([], Box(outline, 1 * density, 3 * density));
			return states;
		}

		private static GradientDrawable Box(AColor stroke, float width, float radius)
		{
			GradientDrawable box = new();
			box.SetColor(AColor.Transparent);
			box.SetCornerRadius(radius);
			box.SetStroke((int)Math.Round(width), stroke);
			return box;
		}

		/// <summary>A radio button or a check box: primary when checked, outline otherwise.</summary>
		private static void ApplyCompoundButton(CompoundButton button, bool dark)
		{
			Microsoft.Maui.Graphics.Color onSurface = Utils.Ui.AppColors.OnSurface(dark);
			AColor primary = Utils.Ui.AppColors.Primary(dark).ToPlatform();
			AColor outline = Utils.Ui.AppColors.Outline(dark).ToPlatform();
			AColor onPrimary = Utils.Ui.AppColors.OnPrimary(dark).ToPlatform();

			int[][] states = [[-Android.Resource.Attribute.StateEnabled], [Android.Resource.Attribute.StateChecked], []];
			AColor disabled = WithAlpha(onSurface, 0.38f);
			button.ButtonTintList = new ColorStateList(states, [disabled, primary, outline]);
			button.ButtonTintMode = Android.Graphics.PorterDuff.Mode.SrcIn;

			// The tick of a Material check box is a drawable of its own: the box follows buttonTint, the mark follows
			// buttonIconTint, whose default comes from the compiled theme (?attr/colorOnPrimary) and therefore only
			// knows the light and the dark palette of the resources, never the scheme of the app. It is written here
			// from the scheme, the same way the box is.
			if (button is Google.Android.Material.CheckBox.MaterialCheckBox checkBox)
			{
				checkBox.ButtonIconTintList = new ColorStateList(states, [disabled, onPrimary, onPrimary]);
				checkBox.ButtonIconTintMode = Android.Graphics.PorterDuff.Mode.SrcIn;
			}

			button.RefreshDrawableState();
		}

		/// <summary>
		/// A switch: the track, the thumb and the halo of a press. The halo of the platform comes from the compiled
		/// theme, so the ripple layers inside the drawables are recoloured as well.
		/// </summary>
		/// <summary>
		/// A switch drawn to the size of Material 3 (a 52 by 32 track with a 24 thumb), with the halo of a press as a
		/// ripple layer of the thumb: the drawables of the theme cannot follow a scheme that changes while the app
		/// runs, and a tint only recolours their shape, never the halo.
		/// </summary>
		/// <summary>A switch: the colours of the track, the thumb and the halo of a press.</summary>
		/// <summary>A switch: the colours of the track, the ring of the Material switch, the thumb and the halo.</summary>
		/// <summary>
		/// A switch drawn to the size of Material 3: a 52 by 32 track and a 24 thumb with the halo of a press as a
		/// ripple layer of its own. The drawables of the theme cannot follow a scheme that changes while the app runs,





		internal static AColor WithAlpha(Microsoft.Maui.Graphics.Color color, float alpha) =>
			AColor.Argb((byte)Math.Round(Math.Clamp(alpha, 0f, 1f) * 255), (byte)Math.Round(color.Red * 255),
				(byte)Math.Round(color.Green * 255), (byte)Math.Round(color.Blue * 255));

		/// <summary>A rounded surface for a popup.</summary>
		internal static GradientDrawable Rounded(AColor color, float radius, float density)
		{
			GradientDrawable shape = new();
			shape.SetColor(color);
			shape.SetCornerRadius(radius * density);
			return shape;
		}
	}

	/// <summary>A text entry: the box and the cursor come from the scheme, not from the theme.</summary>
	public sealed class ThemedEntryHandler : EntryHandler
	{
		protected override void ConnectHandler(MauiAppCompatEditText platformView)
		{
			base.ConnectHandler(platformView);
			ThemedHandlers.Track(platformView);
		}
	}

	/// <summary>A multi line editor, including <see cref="OutlinedEditor"/>, in the same box.</summary>
	public sealed class ThemedEditorHandler : EditorHandler
	{
		protected override void ConnectHandler(MauiAppCompatEditText platformView)
		{
			base.ConnectHandler(platformView);
			ThemedHandlers.Track(platformView);
		}
	}


	/// <summary>
	/// A picker whose list is a dropdown of the app: the list of the platform is a Material dialog themed by the
	/// compiled theme, and it opened a second dialog when the handler of MAUI was left listening to the tap as well.
	/// </summary>
	public sealed class ThemedPickerHandler : PickerHandler
	{
		private long _lastShown;
		private float _downX;
		private float _downY;
		private bool _moved;

		protected override void ConnectHandler(MauiPicker platformView)
		{
			base.ConnectHandler(platformView);

			// The listener of MAUI opens the dialog of the platform from a tap; only the touch below is used, so that
			// the list opens once, on release, and not when the gesture is a scroll that started on the field.
			platformView.SetOnClickListener(null);
			platformView.Clickable = true;
			platformView.Focusable = false;
			platformView.Touch += OnTouch;

			ThemedHandlers.Track(platformView);
		}

		protected override void DisconnectHandler(MauiPicker platformView)
		{
			platformView.Touch -= OnTouch;
			base.DisconnectHandler(platformView);
		}

		private void OnTouch(object? sender, Android.Views.View.TouchEventArgs e)
		{
			if (e.Event is not { } motion || PlatformView?.Context is not { } context)
			{
				e.Handled = false;
				return;
			}

			float slop = Android.Views.ViewConfiguration.Get(context).ScaledTouchSlop;

			switch (motion.ActionMasked)
			{
				case Android.Views.MotionEventActions.Down:
					_downX = motion.GetX();
					_downY = motion.GetY();
					_moved = false;
					break;

				case Android.Views.MotionEventActions.Move:
					if (Math.Abs(motion.GetX() - _downX) > slop || Math.Abs(motion.GetY() - _downY) > slop)
						_moved = true;

					break;

				case Android.Views.MotionEventActions.Up:
					// A drag that ends on the field is a scroll of the page, not a tap on the list.
					if (!_moved)
						Invoke();

					break;
			}

			e.Handled = false;
		}

		/// <summary>Opens the dropdown once per tap, on release.</summary>
		private void Invoke()
		{
			long now = Android.OS.SystemClock.ElapsedRealtime();

			if (now - Interlocked.Read(ref _lastShown) < 400)
				return;

			Interlocked.Exchange(ref _lastShown, now);

			if (VirtualView is IPicker picker && PlatformView?.Context is { } context)
				ShowDropdown(picker, PlatformView, context);
		}

		/// <summary>The items as a dropdown under the field, in the colours of the scheme.</summary>
		internal static void ShowDropdown(IPicker picker, MauiPicker anchor, Android.Content.Context context)
		{
			bool dark = Utils.Ui.AppColors.IsDarkMode;
			float density = context.Resources?.DisplayMetrics?.Density ?? 1;

			AColor surface = Utils.Ui.AppColors.SurfaceContainer(dark).ToPlatform();
			AColor onSurface = Utils.Ui.AppColors.OnSurface(dark).ToPlatform();
			AColor primary = Utils.Ui.AppColors.Primary(dark).ToPlatform();

			var items = new List<string>();
			foreach (string item in picker.Items)
				items.Add(item);

			var popup = new AndroidX.AppCompat.Widget.ListPopupWindow(context)
			{
				AnchorView = anchor,
				Width = Math.Max(anchor.Width, (int)Math.Round(200 * density)),
			};

			popup.SetAdapter(new PickerAdapter(context, items, onSurface, primary, picker.SelectedIndex));
			popup.SetBackgroundDrawable(ThemedHandlers.Rounded(surface, 12, density));
			popup.SetOnItemClickListener(new PickerItemListener(position =>
			{
				picker.SelectedIndex = position;
				popup.Dismiss();
			}));

			popup.Show();
		}

		/// <summary>Forwards the row that was tapped to the picker.</summary>
		private sealed class PickerItemListener : Java.Lang.Object, AdapterView.IOnItemClickListener
		{
			private readonly Action<int> _selected;

			public PickerItemListener(Action<int> selected) => _selected = selected;

			public void OnItemClick(AdapterView? parent, Android.Views.View? view, int position, long id) => _selected(position);
		}

		/// <summary>The rows of the dropdown, in the colours of the scheme.</summary>
		private sealed class PickerAdapter : ArrayAdapter<string>
		{
			private readonly AColor _text;
			private readonly AColor _selected;
			private readonly int _selectedIndex;

			public PickerAdapter(Android.Content.Context context, List<string> items, AColor text, AColor selected, int selectedIndex)
				: base(context, global::Android.Resource.Layout.SimpleListItem1, items)
			{
				_text = text;
				_selected = selected;
				_selectedIndex = selectedIndex;
			}

			public override Android.Views.View GetView(int position, Android.Views.View? convertView, ViewGroup parent)
			{
				Android.Views.View view = base.GetView(position, convertView, parent)!;
				TextView text = view.FindViewById<TextView>(global::Android.Resource.Id.Text1)!;
				text.SetTextColor(position == _selectedIndex ? _selected : _text);

				float density = parent.Resources?.DisplayMetrics?.Density ?? 1;
				int padding = (int)Math.Round(16 * density);
				text.SetPadding(padding, padding, padding, padding);

				return view;
			}
		}
	}
}
#endif
