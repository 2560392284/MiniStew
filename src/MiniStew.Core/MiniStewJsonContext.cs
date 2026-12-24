namespace MiniStew.Core;

using System.Text.Json.Serialization;
using MiniStew.Core.Models;
using MiniStew.Core.Services;

/// <summary>
/// 源生成 JSON 上下文：NativeAOT 下不使用反射式序列化，避免 AOT / Trim 告警。
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true, AllowTrailingCommas = true, ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip)]
[JsonSerializable(typeof(PopupBlockerSettings))]
[JsonSerializable(typeof(Dictionary<string, string?>))]
[JsonSerializable(typeof(SystemSnapshot))]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class MiniStewJsonContext : JsonSerializerContext
{
}
