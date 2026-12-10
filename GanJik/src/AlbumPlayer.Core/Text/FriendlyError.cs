using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace AlbumPlayer.Core;

/// <summary>
/// Converts raw runtime exceptions into concise, user-friendly localized messages with actionable next steps,
/// avoiding raw English CLR or HTTP exception dumps in the UI.
/// </summary>
public static class FriendlyError {
    const int HrSharingViolation = unchecked((int)0x80070020);
    const int HrLockViolation = unchecked((int)0x80070021);
    const int HrHandleDiskFull = unchecked((int)0x80070027);
    const int HrDiskFull = unchecked((int)0x80070070);

    public static string Explain(Exception? exception) {
        if (exception == null) {
            return L.P(
                "작업 중 예상치 못한 오류가 생겼어요. 잠시 뒤 다시 시도하거나 설정을 확인해 주세요.",
                "An unexpected error occurred. Please try again shortly or check your settings.");
        }

        var ex = exception.GetBaseException();

        if (ex is TimeoutException or TaskCanceledException) {
            return L.P(
                "응답 시간이 너무 오래 걸려 중단했어요. 인터넷 연결이나 컴퓨터 상태를 확인한 뒤 다시 시도해 주세요.",
                "The request timed out. Check your internet connection or PC load and try again.");
        }

        if (ex is OperationCanceledException) {
            return L.P("작업을 취소했어요.", "The operation was cancelled.");
        }

        if (ex is UnauthorizedAccessException) {
            return L.P(
                "접근 권한이 없어 작업을 진행하지 못했어요. 폴더 권한을 확인하거나 다른 폴더에 저장해 주세요.",
                "Permission denied. Check folder permissions or try saving to another folder.");
        }

        if (ex is FileNotFoundException) {
            return L.P(
                "파일을 찾지 못했어요. 파일이 옮겨졌거나 지워졌는지, 외장하드가 연결되어 있는지 확인해 주세요.",
                "Could not find the file. Check whether it was moved, deleted, or on a disconnected drive.");
        }

        if (ex is DirectoryNotFoundException) {
            return L.P(
                "폴더를 찾지 못했어요. 폴더가 지워졌거나 외장하드 연결이 끊어졌는지 확인해 주세요.",
                "Could not find the folder. Check whether it was deleted or the drive was disconnected.");
        }

        if (ex is DriveNotFoundException) {
            return L.P(
                "드라이브를 찾지 못했어요. 외장하드나 USB가 제대로 연결되어 있는지 확인해 주세요.",
                "Could not find the drive. Check that the external drive or USB is connected.");
        }

        if (ex is PathTooLongException) {
            return L.P(
                "파일 경로가 너무 길어 처리하지 못했어요. 더 짧은 폴더 이름으로 옮겨서 시도해 주세요.",
                "The file path is too long. Try moving the file to a folder with a shorter path.");
        }

        if (ex is IOException ioEx) {
            if (ioEx.HResult is HrDiskFull or HrHandleDiskFull) {
                return L.P(
                    "저장 공간이 부족해요. 드라이브 공간을 비운 뒤 다시 시도해 주세요.",
                    "Not enough disk space. Free up space on the drive and try again.");
            }
            if (ioEx.HResult is HrSharingViolation or HrLockViolation) {
                return L.P(
                    "다른 프로그램이 이 파일을 사용 중이에요. 해당 프로그램을 닫고 다시 시도해 주세요.",
                    "Another program is using this file. Close it and try again.");
            }
            return L.P(
                "파일을 읽거나 저장하지 못했어요. 다른 프로그램에서 사용 중이거나 저장 공간·연결에 문제가 없는지 확인해 주세요.",
                "Could not read or save the file. Check whether it is in use, out of space, or disconnected.");
        }

        if (ex is HttpRequestException httpEx) {
            return httpEx.StatusCode switch {
                HttpStatusCode.Unauthorized => L.P(
                    "인증에 실패했어요(401). AI 연결 설정에서 API 키나 로그인 상태를 확인해 주세요.",
                    "Authentication failed (401). Check your API key or sign-in status in AI connection settings."),
                HttpStatusCode.Forbidden => L.P(
                    "접근이 거부됐어요(403). API 키 권한이나 요금제·계정 상태를 확인해 주세요.",
                    "Access denied (403). Check your API key permissions, plan, or account status."),
                HttpStatusCode.NotFound => L.P(
                    "요청한 주소나 모델을 찾지 못했어요(404). AI 연결 설정에서 모델 이름과 주소를 확인해 주세요.",
                    "The requested endpoint or model was not found (404). Check the model name and URL in AI connection settings."),
                HttpStatusCode.TooManyRequests => L.P(
                    "요청이 너무 많거나 사용 한도에 도달했어요(429). 잠시 뒤 다시 시도하거나 요금제 한도를 확인해 주세요.",
                    "Too many requests or rate limit reached (429). Try again shortly or check your plan limits."),
                HttpStatusCode code when (int)code >= 500 => L.P(
                    "외부 서버에 일시적인 오류가 생겼어요. 잠시 뒤 다시 시도해 주세요.",
                    "The remote server encountered a temporary error. Please try again shortly."),
                _ => L.P(
                    "네트워크에 연결하지 못했어요. 인터넷 연결이나 서버 주소를 확인해 주세요.",
                    "Could not connect to the network. Check your internet connection or server URL."),
            };
        }

        if (ex is UriFormatException) {
            return L.P(
                "서버 주소 형식이 올바르지 않아요. http:// 또는 https://로 시작하는 주소를 확인해 주세요.",
                "The server URL format is invalid. Check that it starts with http:// or https://.");
        }

        if (ex is OutOfMemoryException) {
            return L.P(
                "메모리가 부족해 작업을 끝내지 못했어요. 다른 프로그램을 닫거나 더 작은 크기·짧은 구간으로 시도해 주세요.",
                "Not enough memory to complete the task. Close other apps or try a smaller size or shorter range.");
        }

        if (ex is InvalidDataException or JsonException) {
            return L.P(
                "파일이나 응답 형식을 읽지 못했어요. 파일이 손상되었거나 지원하지 않는 형식일 수 있어요.",
                "Could not read the file or response format. It may be corrupted or unsupported.");
        }

        string msg = ex.Message ?? "";
        if (msg.Contains("401", StringComparison.Ordinal) || msg.Contains("Unauthorized", StringComparison.OrdinalIgnoreCase)) {
            return L.P(
                "인증에 실패했어요(401). AI 연결 설정에서 API 키나 로그인 상태를 확인해 주세요.",
                "Authentication failed (401). Check your API key or sign-in status in AI connection settings.");
        }
        if (msg.Contains("403", StringComparison.Ordinal) || msg.Contains("Forbidden", StringComparison.OrdinalIgnoreCase)) {
            return L.P(
                "접근이 거부됐어요(403). API 키 권한이나 요금제·계정 상태를 확인해 주세요.",
                "Access denied (403). Check your API key permissions, plan, or account status.");
        }
        if (msg.Contains("timed out", StringComparison.OrdinalIgnoreCase) || msg.Contains("timeout", StringComparison.OrdinalIgnoreCase)) {
            return L.P(
                "응답 시간이 너무 오래 걸려 중단했어요. 인터넷 연결이나 컴퓨터 상태를 확인한 뒤 다시 시도해 주세요.",
                "The request timed out. Check your internet connection or PC load and try again.");
        }

        // Preserve already-localized messages produced by internal services.
        if (ContainsCjkOrHangul(msg)) return msg;

        return L.P(
            "작업 중 예상치 못한 오류가 생겼어요. 잠시 뒤 다시 시도하거나 설정을 확인해 주세요.",
            "An unexpected error occurred. Please try again shortly or check your settings.");
    }

    static bool ContainsCjkOrHangul(string text) {
        foreach (char c in text) {
            if (c >= '\uAC00' && c <= '\uD7A3') return true; // Hangul Syllables
            if (c >= '\u3040' && c <= '\u30FF') return true; // Hiragana / Katakana
            if (c >= '\u4E00' && c <= '\u9FFF') return true; // CJK Unified Ideographs
        }
        return false;
    }
}
