namespace Eychi.Services;

public enum ErrorKind
{
    Other,
    Microphone,
    MicPrivacy,
    NoMicDevice,
    AsrMissing,
    Key,
    Offline,
    Limit,
    Slow,
    Cancelled
}

public enum RecoveryAction
{
    None,
    Retry,
    OpenSettings,
    OpenVoiceSettings,
    OpenMicPrivacy
}

public sealed record ErrorAdviceInfo(ErrorKind Kind, string Title, string Detail, string ActionLabel, RecoveryAction Action);

/// <summary>
/// Maps raw backend/audio errors into calm, plain-language Uzbek messages with one-click recovery actions.
/// Adapted from OpenSky's app/trouble.js. Pure logic, unit-testable on any OS.
/// </summary>
public static class ErrorAdvice
{
    public static ErrorAdviceInfo Classify(string? message, bool isCancelled = false)
    {
        if (isCancelled)
            return new(ErrorKind.Cancelled, "To‘xtatildi", "Vazifa to‘xtatildi. Xohlasangiz qayta urining.", "Qayta urinish", RecoveryAction.Retry);

        var m = (message ?? "").Trim();
        var low = m.ToLowerInvariant();

        if (low.Contains("privacy") || low.Contains("ruxsat") && low.Contains("mikrofon"))
            return new(ErrorKind.MicPrivacy, "Mikrofonga ruxsat berilmagan",
                "Windows sozlamalaridan mikrofon ruxsatini yoqing.", "Ruxsatni ochish", RecoveryAction.OpenMicPrivacy);

        if (low.Contains("mikrofon topilmadi") || low.Contains("no microphone") || low.Contains("devicecount == 0"))
            return new(ErrorKind.NoMicDevice, "Mikrofon topilmadi",
                "Mikrofon ulanganini tekshiring yoki yozib buyruq bering.", "Ovoz sozlamalari", RecoveryAction.OpenVoiceSettings);

        if (low.Contains("tinyasr") || low.Contains("uz.tzf") || low.Contains("ovoz modeli"))
            return new(ErrorKind.AsrMissing, "Ovoz modeli tayyor emas",
                "asr papkasida tinyasr.dll, uz.tzf va silero_vad.onnx borligini tekshiring.", "Ovoz sozlamalari", RecoveryAction.OpenVoiceSettings);

        if (low.Contains("mikrofon") || low.Contains("microphone") || low.Contains("signal kelmadi") || low.Contains("ovoz kelmayapti"))
            return new(ErrorKind.Microphone, "Mikrofon bilan muammo",
                m.Length > 0 ? m : "Mikrofon ulanganini va ovozi ochiqligini tekshiring.", "Qayta urinish", RecoveryAction.Retry);

        if (low.Contains("api kalit") || low.Contains("api key") || low.Contains("401") || low.Contains("kaliti topilmadi") || low.Contains("unauthorized"))
            return new(ErrorKind.Key, "API kalitni tekshiring",
                "Sozlamalarda DeepSeek kalitini kiriting yoki yangilang.", "Sozlamalar", RecoveryAction.OpenSettings);

        if (low.Contains("limit") || low.Contains("quota") || low.Contains("429") || low.Contains("credit"))
            return new(ErrorKind.Limit, "Limit tugadi",
                "Bugungi limit yoki balans tugadi. Keyinroq urinib ko‘ring.", "Sozlamalar", RecoveryAction.OpenSettings);

        if (low.Contains("sekin") || low.Contains("timeout") || low.Contains("timed out"))
            return new(ErrorKind.Slow, "Javob kechikdi",
                "Server sekin javob berdi. Qayta urinib ko‘ring.", "Qayta urinish", RecoveryAction.Retry);

        if (low.Contains("internet") || low.Contains("ulanib bo‘lmadi") || low.Contains("network") || low.Contains("dns") || low.Contains("connection"))
            return new(ErrorKind.Offline, "Internet uzilgan",
                "Tarmoq ulanishini tekshiring va qayta urinib ko‘ring.", "Qayta urinish", RecoveryAction.Retry);

        return new(ErrorKind.Other, "Bajarib bo‘lmadi",
            m.Length > 0 ? m : "Noma’lum xatolik yuz berdi.", "Qayta urinish", RecoveryAction.Retry);
    }
}
