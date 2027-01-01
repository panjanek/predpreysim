using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using HerdSim.Output;
using HerdSim.Recipes;
using SkiaSharp;

namespace HerdSim.Films;

/// <summary>Writes films to disk: numbered frames, videos and single pictures.</summary>
public static class Studio
{
    public static void SaveFrames(Film film, string folder, int height, ParallelOptions parallel)
    {
        Directory.CreateDirectory(folder);
        foreach (string old in Directory.EnumerateFiles(folder, "frame-?????.png").ToList())
            File.Delete(old); // a shorter film must not keep the old end
        Parallel.For(0, film.Frames, parallel, i => Save(film, i, height, Path.Combine(folder, $"frame-{i:D5}.png")));
    }

    public static void SaveStill(Film film, int fps, float second, int height, string path) =>
        Save(film, Math.Clamp((int)(second * fps), 0, film.Frames - 1), height, path);

    /// <summary>Evenly spread moments in one picture, with their seconds.</summary>
    public static void SaveContactSheet(Film film, int fps, int count, string path, ParallelOptions parallel)
    {
        const int columns = 3, height = 360, width = 640, gap = 6;
        var pictures = new SKBitmap[count];
        int At(int k) => (int)((k + 0.5f) * film.Frames / count);
        Parallel.For(0, count, parallel, k => pictures[k] = film.Draw(At(k), height));
        using var sheet = new SKBitmap(columns * (width + gap) - gap, (count + columns - 1) / columns * (height + gap) - gap);
        using var canvas = new SKCanvas(sheet);
        canvas.Clear(SKColors.DimGray);
        for (int k = 0; k < count; k++)
        {
            float x = k % columns * (width + gap), y = k / columns * (height + gap);
            canvas.DrawBitmap(pictures[k], x, y, new SKSamplingOptions(SKFilterMode.Nearest));
            canvas.Text($"{(float)At(k) / fps:0.0} s", x + width / 2f, y + 16, 12, SKColors.Gray, SKTextAlign.Center);
            pictures[k].Dispose();
        }
        Drawing.Save(sheet, path);
    }

    /// <summary>Turns saved frames into a video. Returns false if ffmpeg is not installed.</summary>
    public static bool Encode(Film film, string frames, string video, int fps, int threads) =>
        Run(Arguments(["-framerate", Text(fps), "-i", Path.Combine(frames, "frame-%05d.png")], film, video, threads), null);

    /// <summary>Draws a video without saving its frames. Returns false if ffmpeg is not installed.</summary>
    public static bool Stream(Film film, string video, int fps, int height, int threads)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(video))!);
        int drawing = Math.Max(1, threads * 2 / 3), encoding = Math.Max(1, threads - drawing);
        using var first = film.Draw(0, height);
        return Run(Arguments(["-f", "rawvideo", "-pixel_format", first.ColorType == SKColorType.Bgra8888 ? "bgra" : "rgba", "-video_size", $"{first.Width}x{first.Height}", "-framerate", Text(fps), "-i", "-"],
            film, video, encoding), input =>
        {
            var parallel = new ParallelOptions { MaxDegreeOfParallelism = drawing };
            var writing = Task.CompletedTask;
            for (int start = 0; start < film.Frames; start += 2 * drawing)
            {
                var batch = new SKBitmap[Math.Min(2 * drawing, film.Frames - start)];
                int from = start;
                Parallel.For(0, batch.Length, parallel, i => batch[i] = film.Draw(from + i, height));
                writing.GetAwaiter().GetResult(); // the next frames are drawn while the last ones are written
                writing = Task.Run(() =>
                {
                    foreach (var frame in batch)
                    {
                        input.Write(frame.GetPixelSpan());
                        frame.Dispose();
                    }
                });
            }
            writing.GetAwaiter().GetResult();
        });
    }

    private static bool Run(string[] arguments, Action<Stream>? feed)
    {
        var start = new ProcessStartInfo("ffmpeg", arguments) { UseShellExecute = false, RedirectStandardInput = feed is not null };
        try
        {
            using var ffmpeg = Process.Start(start)!;
            try
            {
                feed?.Invoke(ffmpeg.StandardInput.BaseStream);
                if (feed is not null) ffmpeg.StandardInput.Close();
            }
            catch (IOException) { } // ffmpeg gave up and says why
            ffmpeg.WaitForExit();
            return ffmpeg.ExitCode == 0 ? true : throw new UserError("ffmpeg failed.");
        }
        catch (Win32Exception) { return false; }
    }

    /// <param name="pictures">What ffmpeg should read the frames from.</param>
    public static string[] Arguments(string[] pictures, Film film, string video, int threads)
    {
        var words = new List<string> { "-loglevel", "error", "-y", "-threads", Text(threads) };
        words.AddRange(pictures);
        if (film.Music is { } music)
        {
            if (!File.Exists(music.File)) throw new UserError($"The music is not there: {music.File}");
            words.AddRange(["-i", music.File, "-filter_complex", Arrange(music, film.Seconds), "-map", "0:v", "-map", "[music]", "-c:a", "aac", "-b:a", "320k", "-ar", "48000"]);
        }
        // Players take HD videos for bt709, so the colours must be converted and labelled that way.
        words.AddRange(["-vf", "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p", "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709",
            "-c:v", "libx264", "-crf", "17", "-movflags", "+faststart", video]);
        return [.. words];
    }

    /// <summary>Joins the bars to play. A new piece fades in just before its first beat, so that the beat itself is untouched.</summary>
    internal static string Arrange(MusicScript music, float seconds)
    {
        const double join = 0.1, end = 2;
        int pieces = Math.Max(1, music.Play.Length);
        string At(double bar) => Text(music.Start + bar * music.Bar);
        var filter = new List<string> { $"[1:a]asplit={pieces}{string.Concat(Enumerable.Range(0, pieces).Select(k => $"[copy{k}]"))}" };
        for (int k = 0; k < pieces; k++)
        {
            string from = k == 0 ? "0" : Text(music.Start + music.Play[k][0] * music.Bar - join), to = k == pieces - 1 ? "" : $":end={At(music.Play[k][1])}";
            filter.Add($"[copy{k}]atrim=start={from}{to},asetpts=PTS-STARTPTS[piece{k}]");
        }
        string last = "piece0";
        for (int k = 1; k < pieces; k++)
        {
            filter.Add($"[{last}][piece{k}]acrossfade=duration={Text(join)}:curve1=qsin:curve2=qsin[join{k}]");
            last = $"join{k}";
        }
        filter.Add($"[{last}]atrim=end={Text(seconds)},afade=t=out:start_time={Text(Math.Max(0, seconds - end))}:duration={Text(end)}[music]");
        return string.Join(";", filter);
    }

    private static string Text(double number) => number.ToString("0.######", CultureInfo.InvariantCulture);

    private static void Save(Film film, int frame, int height, string path)
    {
        using var bitmap = film.Draw(frame, height);
        using var pixels = bitmap.PeekPixels();
        using var data = pixels.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 3))!; // quick; the default takes several times as long
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var file = File.Create(path);
        data.SaveTo(file);
    }
}
