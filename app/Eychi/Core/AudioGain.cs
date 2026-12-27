namespace Eychi.Services;

/// <summary>A quiet or far microphone gives the speech model very little to work with: bring a quiet phrase up to a normal level first.</summary>
public static class AudioGain
{
    public const float TargetPeak = 0.6f, MaxGain = 8f;

    public static void Normalize(float[] pcm)
    {
        float peak = 0;
        foreach (var v in pcm) peak = Math.Max(peak, Math.Abs(v));
        if (peak < 0.005f || peak >= TargetPeak) return; // silence stays silence; loud enough stays as it is
        float g = Math.Min(MaxGain, TargetPeak / peak);
        for (int i = 0; i < pcm.Length; i++) pcm[i] *= g;
    }
}
