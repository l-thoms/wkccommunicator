namespace WkcCommunicator.Utils.Ui
{
	/// <summary>
	/// CAM16 with the viewing conditions Material uses (D65 white, background and adapting luminance at tone 50,
	/// average surround, no discounting). These are the conditions under which the hue and the chroma of HCT are
	/// defined, so a colour converted here agrees with the colour another Material 3 application derives.
	/// </summary>
	public static class Cam16
	{
		// D65, scaled to 100.
		private const double WhiteX = 95.047;
		private const double WhiteY = 100.0;
		private const double WhiteZ = 108.883;

		// Surround: average.
		private const double Surround = 2.0;

		private static readonly double[] RgbD;
		private static readonly double Aw;
		private static readonly double Fl;
		private static readonly double N;
		private static readonly double Nbb;
		private static readonly double Nc;
		private static readonly double Ncb;
		private static readonly double C;
		private static readonly double Z;

		static Cam16()
		{
			double rW = 0.401288 * WhiteX + 0.650173 * WhiteY - 0.051461 * WhiteZ;
			double gW = -0.250268 * WhiteX + 1.204414 * WhiteY + 0.045854 * WhiteZ;
			double bW = -0.002079 * WhiteX + 0.048952 * WhiteY + 0.953127 * WhiteZ;

			double f = 0.8 + Surround / 10.0;
			double c = f >= 0.9 ? Lerp(0.59, 0.69, (f - 0.9) * 10) : Lerp(0.525, 0.59, (f - 0.8) * 10);

			double adaptingLuminance = 200.0 / Math.PI * ColorSpaces.YFromLstar(50.0) / 100.0;
			double d = f * (1 - 1.0 / 3.6 * Math.Exp((-adaptingLuminance - 42) / 92.0));
			d = Math.Clamp(d, 0, 1);

			double nc = f;
			double[] rgbD =
			[
				d * (100.0 / rW) + 1 - d,
				d * (100.0 / gW) + 1 - d,
				d * (100.0 / bW) + 1 - d,
			];

			double k = 1 / (5 * adaptingLuminance + 1);
			double k4 = k * k * k * k;
			double k4F = 1 - k4;
			double fl = k4 * adaptingLuminance + 0.1 * k4F * k4F * Math.Cbrt(5 * adaptingLuminance);

			double n = ColorSpaces.YFromLstar(50.0) / (WhiteY / 100.0);
			double z = 1.48 + Math.Sqrt(n);
			double nbb = 0.725 / Math.Pow(n, 0.2);
			double[] rgbAFactors =
			[
				Math.Pow(fl * rgbD[0] * rW / 100.0, 0.42),
				Math.Pow(fl * rgbD[1] * gW / 100.0, 0.42),
				Math.Pow(fl * rgbD[2] * bW / 100.0, 0.42),
			];
			double[] rgbA =
			[
				400 * rgbAFactors[0] / (rgbAFactors[0] + 27.13),
				400 * rgbAFactors[1] / (rgbAFactors[1] + 27.13),
				400 * rgbAFactors[2] / (rgbAFactors[2] + 27.13),
			];
			double aw = (2 * rgbA[0] + rgbA[1] + 0.05 * rgbA[2]) * nbb;

			RgbD = rgbD;
			Aw = aw;
			Fl = fl;
			N = n;
			Nbb = nbb;
			Nc = nc;
			Ncb = nbb;
			C = c;
			Z = z;
		}

		/// <summary>The hue (degrees) and the chroma (unbounded, around 40 is a strong accent) of XYZ.</summary>
		public static (double Hue, double Chroma) FromXyz(double x, double y, double z)
		{
			double rC = 0.401288 * x + 0.650173 * y - 0.051461 * z;
			double gC = -0.250268 * x + 1.204414 * y + 0.045854 * z;
			double bC = -0.002079 * x + 0.048952 * y + 0.953127 * z;

			double rD = RgbD[0] * rC;
			double gD = RgbD[1] * gC;
			double bD = RgbD[2] * bC;

			double rA = Response(rD);
			double gA = Response(gD);
			double bA = Response(bD);

			double a = (11 * rA - 12 * gA + bA) / 11;
			double b = (rA + gA - 2 * bA) / 9;
			double u = (20 * rA + 20 * gA + 21 * bA) / 20;
			double p2 = (40 * rA + 20 * gA + bA) / 20;

			double degrees = Math.Atan2(b, a) * 180 / Math.PI;
			double hue = degrees < 0 ? degrees + 360 : degrees >= 360 ? degrees - 360 : degrees;
			double hueRadians = hue * Math.PI / 180;

			double eHue = 0.25 * (Math.Cos(hueRadians + 2) + 3.8);
			double ac = p2 * Nbb;
			double p1 = 50000.0 / 13.0 * Nc * Ncb * eHue;
			double j = 100 * Math.Pow(ac / Aw, C * Z);

			double k = Math.Pow(1.64 - Math.Pow(0.29, N), 0.73);
			double t = p1 * Math.Sqrt(a * a + b * b) / (u + 0.305);
			double chroma = t <= 0 ? 0 : Math.Pow(t, 0.9) * Math.Sqrt(j / 100) * k;

			return (hue, chroma);
		}

		/// <summary>CIE XYZ of the colour with the given hue, lightness (CAM16 J) and chroma.</summary>
		public static (double X, double Y, double Z) ToXyz(double hue, double j, double chroma)
		{
			double hueRadians = hue * Math.PI / 180;

			if (chroma < 0.0001 || j < 0.0001)
				return NeutralXyz(j);

			double k = Math.Pow(1.64 - Math.Pow(0.29, N), 0.73);
			double t = Math.Pow(chroma / (Math.Sqrt(j / 100) * k), 1 / 0.9);

			double p2 = Aw * Math.Pow(j / 100, 1 / (C * Z)) / Nbb;
			double p2a = p2 + 0.305;
			double eHue = 0.25 * (Math.Cos(hueRadians + 2) + 3.8);
			double p1 = 50000.0 / 13.0 * Nc * Ncb * eHue;

			double hSin = Math.Sin(hueRadians);
			double hCos = Math.Cos(hueRadians);

			double gamma = 23 * p2a * t / (23 * p1 + 11 * t * hCos + 108 * t * hSin);
			double a = gamma * hCos;
			double b = gamma * hSin;

			double rA = (460 * p2a + 451 * a + 288 * b) / 1403;
			double gA = (460 * p2a - 891 * a - 261 * b) / 1403;
			double bA = (460 * p2a - 220 * a - 6300 * b) / 1403;

			double rF = Unresponse(rA) / RgbD[0];
			double gF = Unresponse(gA) / RgbD[1];
			double bF = Unresponse(bA) / RgbD[2];

			double x = 1.86206786 * rF - 1.01125463 * gF + 0.14918677 * bF;
			double y = 0.38752654 * rF + 0.62144744 * gF - 0.00897398 * bF;
			double z = -0.01584150 * rF - 0.03412294 * gF + 1.04996444 * bF;

			return (x, y, z);
		}

		private static double Response(double value)
		{
			double adapted = Math.Pow(Fl * Math.Abs(value) / 100.0, 0.42);
			return Math.Sign(value) * 400 * adapted / (adapted + 27.13);
		}

		private static double Unresponse(double value)
		{
			double magnitude = Math.Abs(value);
			double baseValue = Math.Max(0, 27.13 * magnitude / (400 - magnitude));
			return Math.Sign(value) * 100.0 / Fl * Math.Pow(baseValue, 1 / 0.42);
		}

		/// <summary>The XYZ of a neutral with CAM16 lightness <paramref name="j"/>.</summary>
		private static (double X, double Y, double Z) NeutralXyz(double j)
		{
			double p2a = Aw * Math.Pow(j / 100, 1 / (C * Z)) / Nbb + 0.305;

			double rA = (460 * p2a) / 1403;
			double gA = (460 * p2a) / 1403;
			double bA = (460 * p2a) / 1403;

			double rF = Unresponse(rA) / RgbD[0];
			double gF = Unresponse(gA) / RgbD[1];
			double bF = Unresponse(bA) / RgbD[2];

			double x = 1.86206786 * rF - 1.01125463 * gF + 0.14918677 * bF;
			double y = 0.38752654 * rF + 0.62144744 * gF - 0.00897398 * bF;
			double z = -0.01584150 * rF - 0.03412294 * gF + 1.04996444 * bF;

			return (x, y, z);
		}

		private static double Lerp(double start, double stop, double amount) => start + (stop - start) * amount;
	}
}
