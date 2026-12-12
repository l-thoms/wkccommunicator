using System;
using System.Collections.Generic;
using System.Text;

namespace WkcCommunicator.Controls
{
	public partial class OutlinedEditor : Editor
	{
		// Insets of the Material 3 outlined text field, in dp.
		private const double EdgeHorizontalInset = 16;
		private const double EdgeVerticalInset = 12;
		// The editor is the platform text field with a native outlined background
		// (drawable/outlined_editor_background.xml): that drawable paints the box and switches to the
		// accent colour while the field has focus, so no wrapper or extra event handling is involved.
		// The text needs the insets the platform underline background used to provide.
		protected override void OnHandlerChanged()
		{
			base.OnHandlerChanged();
#if ANDROID
			if (Handler?.PlatformView is not Android.Widget.EditText editText ||
				editText.Resources?.DisplayMetrics is null)
				return;

			// The box is painted by the handler of the editor (see ThemedHandlers): it is built from the colours of
			// the current scheme, which the drawable of the theme cannot follow.
			var density = editText.Resources.DisplayMetrics.Density;
			editText.SetPadding(
				(int)(EdgeHorizontalInset * density),
				(int)(EdgeVerticalInset * density),
				(int)(EdgeHorizontalInset * density),
				(int)(EdgeVerticalInset * density));
#endif
		}
	}
}
