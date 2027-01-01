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

    /// <summary>Turns frames into a video. Returns false if ffmpeg is not installed.</summary>
    public static bool Encode(string frames, string video, int fps, int threads)
    {
        var start = new ProcessStartInfo("ffmpeg", Arguments(frames, video, fps, threads)) { UseShellExecute = false };
        try
        {
            using var ffmpeg = Process.Start(start)!;
            ffmpeg.WaitForExit();
            return ffmpeg.ExitCode == 0 ? true : throw new UserError($"ffmpeg failed on {frames}.");
        }
        catch (Win32Exception) { return false; }
    }

    public static string[] Arguments(string frames, string video, int fps, int threads) =>
    [
        "-loglevel", "error", "-y", "-threads", threads.ToString(CultureInfo.InvariantCulture), "-framerate", fps.ToString(CultureInfo.InvariantCulture),
        "-i", Path.Combine(frames, "frame-%05d.png"), "-c:v", "libx264", "-crf", "17", "-pix_fmt", "yuv420p", "-movflags", "+faststart", video,
    ];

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
