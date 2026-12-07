using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ForestFocus.Core;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace ForestFocus.App
{
    /// <summary>What Windows read in a picture.</summary>
    internal sealed class GrabReading
    {
        public GrabReadResult Result;
        public readonly List<string> Lines = new List<string>();
        public string Text { get { return GrabText.Join(Lines); } }
    }

    /// <summary>
    /// Windows' own offline text recognition (Windows.Media.Ocr) in the languages of the owner's Windows. It only
    /// ever reads the picture it is given: the app gives it the area you picked, a test gives it a picture it drew.
    /// Nothing here uses WPF, so the unit tests run the very same code.
    /// </summary>
    internal static class GrabOcr
    {
        /// <summary>The largest side Windows reads (bigger pictures are shrunk first).</summary>
        public static int MaxSide
        {
            get
            {
                try { return (int)OcrEngine.MaxImageDimension; }
                catch (Exception) { return 2600; }
            }
        }

        /// <summary>True when Windows has a language it can read text in.</summary>
        public static bool HasLanguage
        {
            get
            {
                try { return OcrEngine.TryCreateFromUserProfileLanguages() != null; }
                catch (Exception) { return false; }
            }
        }

        /// <summary>Reads a picture given as 32-bit BGRA pixels (w x h, rows without padding).</summary>
        public static async Task<GrabReading> ReadAsync(byte[] bgra, int w, int h)
        {
            var reading = new GrabReading { Result = GrabReadResult.Read };
            OcrEngine engine;
            try { engine = OcrEngine.TryCreateFromUserProfileLanguages(); }
            catch (Exception) { engine = null; }
            if (engine == null) { reading.Result = GrabReadResult.NoLanguage; return reading; }
            if (bgra == null || w <= 0 || h <= 0 || bgra.Length < w * h * 4) { reading.Result = GrabReadResult.Failed; return reading; }
            try
            {
                IBuffer buffer;
                using (var writer = new DataWriter())
                {
                    writer.WriteBytes(bgra);
                    buffer = writer.DetachBuffer();
                }
                using (SoftwareBitmap picture = SoftwareBitmap.CreateCopyFromBuffer(buffer, BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Premultiplied))
                {
                    OcrResult result = await Done(engine.RecognizeAsync(picture));
                    foreach (OcrLine line in result.Lines) reading.Lines.Add(line.Text);
                }
            }
            catch (Exception) { reading.Result = GrabReadResult.Failed; }
            return reading;
        }

        /// <summary>await for one Windows Runtime operation (this file is also built into the unit tests, without MediaHub's helper).</summary>
        private static Task<T> Done<T>(IAsyncOperation<T> op)
        {
            var tcs = new TaskCompletionSource<T>();
            op.Completed = new AsyncOperationCompletedHandler<T>((o, status) =>
            {
                try
                {
                    if (status == AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                    else if (status == AsyncStatus.Canceled) tcs.TrySetCanceled();
                    else tcs.TrySetException(o.ErrorCode ?? new Exception("Windows Runtime operation failed"));
                }
                catch (Exception ex) { tcs.TrySetException(ex); }
            });
            return tcs.Task;
        }
    }
}
