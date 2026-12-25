#if ANDROID
using System.Runtime.CompilerServices;
using Android.Content;
using Android.Graphics;
using Android.Runtime;
using Android.Views;
using AndroidX.Compose.Foundation;
using AndroidX.Compose.Foundation.Interaction;
using AndroidX.Compose.Foundation.Layout;
using AndroidX.Compose.Material3;
using AndroidX.Compose.Runtime;
using AndroidX.Compose.UI;
using AndroidX.Compose.UI.Graphics;
using AndroidX.Compose.UI.Platform;
using AndroidX.Lifecycle;
using AndroidX.SavedState;
using Java.Interop;
using Kotlin.Jvm.Functions;
using WkcCommunicator.Utils.Ui;
using AColor = Android.Graphics.Color;

namespace WkcCommunicator.Controls;

/// <summary>
/// A Material 3 ripple drawn by Jetpack Compose over an unaccented button.
///
/// The platform RippleDrawable is still present in the MaterialButton background, but its ripple mask is
/// disabled. Each button gets a visual-only ComposeView in its parent's ViewGroupOverlay. The overlay is
/// clipped to the button shape and never receives touch: the button's own OnTouchListener feeds the Compose
/// interaction source. Compose therefore owns the whole one-layer press animation on every Android version.
/// </summary>
internal static class ComposeRipple
{
	private static readonly ConditionalWeakTable<Android.Views.View, State> States = new();

	internal static void Attach(Android.Views.View platformView, UnaccentedButton owner, double cornerRadius)
	{
		State state = States.GetValue(platformView, view => new State(view, owner));
		state.Attach(owner, cornerRadius);
	}

	internal static void SetColor(Android.Views.View platformView, int argb)
	{
		if (States.TryGetValue(platformView, out State? state))
			state.SetColor(argb);
	}

	/// <summary>
	/// Stops the platform RippleDrawable from drawing its ripple while keeping its content layers intact.
	/// RippleDrawable.SetColor cannot make a ripple transparent: Android's clampAlpha lifts any colour below
	/// 50% alpha to 50%. The mask layer, however, also exists on API 23, so making that gradient transparent
	/// (and keeping it a GradientDrawable so MAUI's later corner updates still work) silences only the ripple.
	/// </summary>
	internal static void SilencePlatformRipple(Android.Views.View platformView)
	{
		if (platformView.Background is not Android.Graphics.Drawables.RippleDrawable ripple
			|| ripple.NumberOfLayers < 2)
			return;

		Android.Graphics.Drawables.Drawable? mask = ripple.GetDrawable(1);
		if (mask is not null && mask.Alpha != 0)
			mask.Alpha = 0;
	}

	internal static void UpdateCornerRadius(Android.Views.View platformView, double cornerRadius)
	{
		if (States.TryGetValue(platformView, out State? state))
			state.UpdateCornerRadius(cornerRadius);
	}

	/// <summary>Re-reads the button's visibility, alpha, size and corner radius after one of them changes.</summary>
	internal static void Refresh(Android.Views.View platformView, double cornerRadius)
	{
		if (States.TryGetValue(platformView, out State? state))
		{
			state.UpdateCornerRadius(cornerRadius);
			state.SyncVisibility();
		}
	}

	private sealed class NeutralColorProducer
	{
		private int _argb;

		public void Set(int argb) => Volatile.Write(ref _argb, argb);

		// Compose Color is a JVM value class. Its binding exposes the packed long through ColorKt.Color(int).
		public long GetComposeColor() => ColorKt.Color(Volatile.Read(ref _argb));
	}

	// ColorProducer is a Kotlin fun interface whose SAM method is mangled (invoke-0d7_KjU), so a C# class cannot
	// implement it (XA4217). A Java dynamic proxy keeps the producer dynamic without baking the colour into the
	// composition: Compose asks it for the colour when drawing, so a scheme change also recolours an active press.
	private sealed class ColorProducerHandler : Java.Lang.Object, Java.Lang.Reflect.IInvocationHandler
	{
		private readonly NeutralColorProducer _producer;

		public ColorProducerHandler(NeutralColorProducer producer) => _producer = producer;

		public Java.Lang.Object? Invoke(Java.Lang.Object? proxy, Java.Lang.Reflect.Method? method, Java.Lang.Object[]? args)
		{
			string? name = method?.Name;
			if (name is not null && name.StartsWith("invoke", StringComparison.Ordinal))
				return Java.Lang.Long.ValueOf(_producer.GetComposeColor());
			if (name == "hashCode")
				return Java.Lang.Integer.ValueOf(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(proxy));
			if (name == "equals")
				return Java.Lang.Boolean.ValueOf(ReferenceEquals(proxy, args?[0]));
			if (name == "toString")
				return Java.Lang.String.ValueOf("WkcComposeColorProducer");
			return null;
		}
	}

	private sealed class Content : Java.Lang.Object, IFunction2
	{
		private readonly State _state;

		public Content(State state) => _state = state;

		public Java.Lang.Object? Invoke(Java.Lang.Object? p0, Java.Lang.Object? p1)
		{
			if (p0 is null)
				return Kotlin.Unit.Instance;

			IComposer composer = Android.Runtime.Extensions.JavaCast<IComposer>(p0);
			_state.Render(composer);
			return Kotlin.Unit.Instance;
		}
	}

	private sealed class RoundedOutlineProvider : ViewOutlineProvider
	{
		private float _radius;

		public void SetRadius(float radius) => _radius = radius;

		public override void GetOutline(Android.Views.View? view, Android.Graphics.Outline? outline)
		{
			if (view is null || outline is null || view.Width <= 0 || view.Height <= 0)
				return;

			outline.SetRoundRect(0, 0, view.Width, view.Height, _radius);
		}
	}

	private sealed class State : Java.Lang.Object, Android.Views.View.IOnTouchListener, Android.Views.View.IOnAttachStateChangeListener
	{
		private readonly Android.Views.View _platformView;
		private UnaccentedButton _owner;
		private readonly NeutralColorProducer _colorProducer = new();
		private readonly Java.Lang.Object _colorProxy;
		private readonly IMutableInteractionSource _interactionSource = InteractionSourceKt.MutableInteractionSource();
		private readonly RoundedOutlineProvider _outline = new();
		private readonly IIndicationNodeFactory _indication;

		private ComposeView? _composeView;
		private Android.Views.ViewGroup? _host;
		private Android.Views.ViewGroupOverlay? _overlay;
		private PressInteractionPress? _press;
		private ILifecycleOwner? _lifecycleOwner;
		private ISavedStateRegistryOwner? _savedStateOwner;
		private bool _started;
		private bool _added;
		private double _cornerRadius;

		public State(Android.Views.View platformView, UnaccentedButton owner)
		{
			_platformView = platformView;
			_owner = owner;
			_colorProducer.Set(ThemedHandlers.NeutralStateLayerColor(AppColors.IsDarkMode));
			_colorProxy = CreateColorProducerProxy(_colorProducer);
			// Dp.Unspecified is represented by its raw float value, NaN, on the JVM.
			IColorProducer producer = Java.Lang.Object.GetObject<IColorProducer>(_colorProxy.Handle, JniHandleOwnership.DoNotTransfer)
				?? throw new InvalidOperationException("Compose ColorProducer proxy could not be resolved.");
			_indication = RippleKt.Ripple(producer, bounded: true, radius: float.NaN);
		}

		public void Attach(UnaccentedButton owner, double cornerRadius)
		{
			_owner = owner;
			_cornerRadius = cornerRadius;
			if (!_started)
			{
				_started = true;
				_platformView.SetOnTouchListener(this);
				_platformView.LayoutChange += OnLayoutChange;
				_platformView.AddOnAttachStateChangeListener(this);
			}

			if (_platformView.IsAttachedToWindow)
				EnsureOverlay();
			else
				_platformView.Post(EnsureOverlay);
			UpdateCornerRadius(cornerRadius);
			SyncVisibility();
		}

		public void SetColor(int argb) => _colorProducer.Set(argb);

		public void UpdateCornerRadius(double cornerRadius)
		{
			_cornerRadius = cornerRadius;
			if (_composeView is null)
				return;

			float density = _composeView.Context?.Resources?.DisplayMetrics?.Density ?? 1f;
			float radius = cornerRadius > 0 ? (float)cornerRadius * density : 0f;
			float limit = Math.Min(_platformView.Width, _platformView.Height) / 2f;
			if (limit > 0 && radius > limit)
				radius = limit;
			_outline.SetRadius(radius);
			_composeView.InvalidateOutline();
		}

		private void OnLayoutChange(object? sender, Android.Views.View.LayoutChangeEventArgs e)
		{
			// MAUI runs its own LayoutChange listener first and may rebuild the RippleDrawable when the
			// button has a themed background. Strip the fresh mask again before the next draw.
			SilencePlatformRipple(_platformView);
			SyncVisibility();
		}

		public void OnViewAttachedToWindow(Android.Views.View? view) => EnsureOverlay();

		public void OnViewDetachedFromWindow(Android.Views.View? view) => RemoveOverlay();

		private void EnsureOverlay()
		{
			if (!_platformView.IsAttachedToWindow)
				return;

		if (_platformView.Parent is not Android.Views.ViewGroup host)
			return;

		if (_host is not null && !ReferenceEquals(_host, host))
		{
			RemoveOverlay();
			// A view reparented by a scrolling container or a re-created page must get a fresh overlay
			// bound to the new ViewGroup (and a fresh ComposeView attached to that overlay).
			_overlay = null;
			_host = null;
			_composeView = null;
		}

		SilencePlatformRipple(_platformView);

		if (_overlay is null || _composeView is null)
			{
				if (host.Overlay is not Android.Views.ViewGroupOverlay overlay)
					return;
				if (_platformView.Context is not Context context)
					return;

				ComposeView composeView = new(context);
				composeView.Focusable = false;
				composeView.Clickable = false;
				composeView.LongClickable = false;
				composeView.ImportantForAccessibility = ImportantForAccessibility.No;
				composeView.SetBackgroundColor(AColor.Transparent);
				composeView.OutlineProvider = _outline;
				composeView.ClipToOutline = true;
				SetTreeOwners(composeView);
				composeView.SetContent(new Content(this));

				_composeView = composeView;
				_host = host;
				_overlay = overlay;
			}

			if (!_added)
			{
				_overlay.Add(_composeView);
				_added = true;
				// The overlay container is the parent ComposeView looks at while it resolves the window
				// recomposer; it is not in the activity's normal parent chain, so it needs the owner too.
				if (_lifecycleOwner is not null && _composeView.Parent is Android.Views.View overlayParent)
				{
					ViewTreeLifecycleOwner.Set(overlayParent, _lifecycleOwner);
					if (_savedStateOwner is not null)
						ViewTreeSavedStateRegistryOwner.Set(overlayParent, _savedStateOwner);
				}
			}

			SyncVisibility();
		}

		/// <summary>
		/// SegmentedControl swaps its tonal UnaccentedButton and its selected Button by toggling IsVisible.
		/// A ViewGroupOverlay child is not a child of the layout, so it does not inherit that visibility.
		/// Mirror the button's visibility here and cancel a press hidden in the meantime; otherwise the old
		/// Compose ripple remains above the newly selected button with its previous bounds and corner radius.
		/// </summary>
		public void SyncVisibility()
		{
			if (_composeView is null)
				return;

			_composeView.Alpha = _platformView.Alpha;

			if (_platformView.Visibility != ViewStates.Visible)
			{
				CancelPress();
				if (_composeView.Visibility != ViewStates.Invisible)
					_composeView.Visibility = ViewStates.Invisible;
				return;
			}

			if (_composeView.Visibility != ViewStates.Visible)
				_composeView.Visibility = ViewStates.Visible;

			UpdateBounds(_composeView);
			UpdateCornerRadius(_cornerRadius);
		}

		private void SetTreeOwners(ComposeView composeView)
		{
			ILifecycleOwner? lifecycleOwner = ViewTreeLifecycleOwner.Get(_platformView);
			if (lifecycleOwner is null)
			{
				Context? context = _platformView.Context;
				while (context is ContextWrapper wrapper && context is not Android.App.Activity)
					context = wrapper.BaseContext;
				lifecycleOwner = context as ILifecycleOwner;
			}

			_lifecycleOwner = lifecycleOwner;
			if (lifecycleOwner is not null)
				ViewTreeLifecycleOwner.Set(composeView, lifecycleOwner);

			// ComposeView also insists on a SavedStateRegistryOwner for its window recomposer. The overlay is
			// not in the activity's parent chain, so copy the owner from the platform view that owns this ripple.
			_savedStateOwner = ViewTreeSavedStateRegistryOwner.Get(_platformView);
			if (_savedStateOwner is not null)
				ViewTreeSavedStateRegistryOwner.Set(composeView, _savedStateOwner);
		}

		private void UpdateBounds(ComposeView composeView)
		{
			int width = _platformView.Width;
			int height = _platformView.Height;
			if (width <= 0 || height <= 0)
				return;

			composeView.Measure(
				Android.Views.View.MeasureSpec.MakeMeasureSpec(width, MeasureSpecMode.Exactly),
				Android.Views.View.MeasureSpec.MakeMeasureSpec(height, MeasureSpecMode.Exactly));
			composeView.Layout(_platformView.Left, _platformView.Top, _platformView.Right, _platformView.Bottom);
		}

		private void RemoveOverlay()
		{
			if (_added && _overlay is not null && _composeView is not null)
				_overlay.Remove(_composeView);
			_added = false;
		}

		public void Render(IComposer composer)
		{
			composer.StartReplaceableGroup(unchecked((int)0x574B4352));
			try
			{
				IModifier baseModifier = GetBaseModifier();
				IModifier fill = SizeKt.FillMaxSize(baseModifier, 1f);
				IModifier indication = IndicationKt.Indication(fill, _interactionSource, _indication);
				BoxKt.Box(indication, composer, 0);
			}
			finally
			{
				composer.EndReplaceableGroup();
			}
		}

		public bool OnTouch(Android.Views.View? view, MotionEvent? e)
		{
			if (e is null)
				return false;

			switch (e.ActionMasked)
			{
				case MotionEventActions.Down:
					// Do this before the View's own touch handling starts the platform ripple.
					SilencePlatformRipple(_platformView);
					BeginPress(e.GetX(), e.GetY());
					(_owner as Microsoft.Maui.IButton)?.Pressed();
					break;

				case MotionEventActions.Up:
					ReleasePress();
					(_owner as Microsoft.Maui.IButton)?.Released();
					break;

				case MotionEventActions.Cancel:
					CancelPress();
					(_owner as Microsoft.Maui.IButton)?.Released();
					break;
			}

			return false;
		}

		private void BeginPress(float x, float y)
		{
			CancelPress();
			_press = CreatePress(x, y);
			_interactionSource.TryEmit(_press);
		}

		private void ReleasePress()
		{
			if (_press is null)
				return;

			var release = new PressInteractionRelease(_press);
			_interactionSource.TryEmit(release);
			_press = null;
		}

		private void CancelPress()
		{
			if (_press is null)
				return;

			var cancel = new PressInteractionCancel(_press);
			_interactionSource.TryEmit(cancel);
			_press = null;
		}
	}

	private static IntPtr _modifierCompanion;

	private static Java.Lang.Object CreateColorProducerProxy(NeutralColorProducer producer)
	{
		Java.Lang.Class producerInterface = Java.Lang.Class.FromType(typeof(IColorProducer));
		return Java.Lang.Reflect.Proxy.NewProxyInstance(
			producerInterface.ClassLoader,
			new[] { producerInterface },
			new ColorProducerHandler(producer));
	}

	private static IModifier GetBaseModifier()
	{
		if (_modifierCompanion == IntPtr.Zero)
		{
			IntPtr cls = JNIEnv.FindClass("androidx/compose/ui/Modifier");
			IntPtr fid = JNIEnv.GetStaticFieldID(cls, "Companion", "Landroidx/compose/ui/Modifier$Companion;");
			IntPtr local = JNIEnv.GetStaticObjectField(cls, fid);
			if (local == IntPtr.Zero)
				throw new InvalidOperationException("Compose Modifier.Companion was not initialized.");
			_modifierCompanion = JNIEnv.NewGlobalRef(local);
			JNIEnv.DeleteLocalRef(local);
		}

		IntPtr reference = JNIEnv.NewLocalRef(_modifierCompanion);
		return Java.Lang.Object.GetObject<IModifier>(reference, JniHandleOwnership.TransferLocalRef)
			?? throw new InvalidOperationException("Compose Modifier.Companion could not be resolved.");
	}

	private static PressInteractionPress CreatePress(float x, float y)
	{
		long packedPosition = PackFloats(x, y);
		IntPtr cls = JNIEnv.FindClass("androidx/compose/foundation/interaction/PressInteraction$Press");
		IntPtr ctor;
		IntPtr local;
		try
		{
			ctor = JNIEnv.GetMethodID(cls, "<init>", "(JLkotlin/jvm/internal/DefaultConstructorMarker;)V");
			local = JNIEnv.NewObject(cls, ctor, new JValue(packedPosition), new JValue(IntPtr.Zero));
		}
		catch (Exception)
		{
			ctor = JNIEnv.GetMethodID(cls, "<init>", "(J)V");
			local = JNIEnv.NewObject(cls, ctor, new JValue(packedPosition));
		}

		return Java.Lang.Object.GetObject<PressInteractionPress>(local, JniHandleOwnership.TransferLocalRef)
			?? throw new InvalidOperationException("Compose PressInteraction.Press could not be created.");
	}

	private static long PackFloats(float first, float second)
	{
		uint firstBits = unchecked((uint)BitConverter.SingleToInt32Bits(first));
		uint secondBits = unchecked((uint)BitConverter.SingleToInt32Bits(second));
		return unchecked((long)(((ulong)firstBits << 32) | secondBits));
	}
}
#endif
