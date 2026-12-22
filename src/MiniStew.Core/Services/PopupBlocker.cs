namespace MiniStew.Core.Services;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using MiniStew.Core.Interop;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;

/// <summary>
/// 弹窗拦截器。
/// 设计原则：
/// 1. 使用 SetWinEventHook(EVENT_OBJECT_SHOW) 监听新窗口出现，属于只读监听，不注入、不驱动；
/// 2. 命中规则后只发送 WM_CLOSE，绝不结束进程；
/// 3. 默认观察模式 + 功能默认关闭，用户显式开启后才会真正挂钩与拦截；
/// 4. 规则与白名单持久化到 %LocalAppData%\MiniStew\popup-rules.json，用户可自由增删。
/// </summary>
public sealed class PopupBlocker : IDisposable
{
    /// <summary>规则文件名</summary>
    public const string RulesFileName = "popup-rules.json";

    /// <summary>WinEvent 回调中判定的窗口对象标识（OBJID_WINDOW）</summary>
    private const int ObjIdWindow = 0;

    /// <summary>去重窗口缓存上限</summary>
    private const int MaxSeenWindows = 512;

    /// <summary>窗口标题读取上限</summary>
    private const int MaxTitleLength = 512;

    private const uint ProcessQueryLimitedInformation = 0x1000;

    private readonly object _gate = new();
    private readonly List<PopupEventInfo> _recent = new();
    private readonly HashSet<IntPtr> _seenWindows = new();
    private readonly Queue<IntPtr> _seenOrder = new();
    private readonly string _rulesPath;

    private PopupBlockerSettings _settings;
    private Thread? _hookThread;
    private uint _hookThreadId;
    private IntPtr _hook;
    private NativeMethods.WinEventProc? _callback;
    private volatile bool _stopRequested;
    private volatile bool _running;

    public PopupBlocker()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MiniStew",
            RulesFileName))
    {
    }

    public PopupBlocker(string rulesFilePath)
    {
        if (string.IsNullOrWhiteSpace(rulesFilePath)) throw new ArgumentException("规则文件路径不能为空", nameof(rulesFilePath));
        _rulesPath = rulesFilePath;
        _settings = LoadOrCreateSettings();
    }

    /// <summary>规则文件完整路径</summary>
    public string RulesFilePath => _rulesPath;

    /// <summary>当前配置快照</summary>
    public PopupBlockerSettings Settings
    {
        get
        {
            lock (_gate) return _settings;
        }
    }

    /// <summary>最近命中记录（新的在前，最多 MaxRecentEvents 条）</summary>
    public IReadOnlyList<PopupEventInfo> RecentEvents
    {
        get
        {
            lock (_gate) return _recent.ToArray();
        }
    }

    /// <summary>当前是否已挂钩监听</summary>
    public bool IsRunning => _running;

    /// <summary>当前工作模式</summary>
    public PopupBlockerMode Mode
    {
        get
        {
            lock (_gate) return ParseMode(_settings.Mode);
        }
    }

    /// <summary>当前是否已启用（总开关）</summary>
    public bool IsEnabled
    {
        get
        {
            lock (_gate) return _settings.Enabled;
        }
    }

    #region 状态与持久化

    /// <summary>获取运行状态快照，供 UI 与 Service 展示</summary>
    public PopupBlockerStatus GetStatus()
    {
        lock (_gate)
        {
            var enabledRules = 0;
            foreach (var rule in _settings.Rules)
            {
                if (rule.Enabled) enabledRules++;
            }

            return new PopupBlockerStatus(
                Running: _running,
                Enabled: _settings.Enabled,
                Mode: ParseMode(_settings.Mode),
                RuleCount: _settings.Rules.Count,
                EnabledRuleCount: enabledRules,
                WhitelistCount: _settings.Whitelist.Count,
                RulesFilePath: _rulesPath);
        }
    }

    /// <summary>把当前内存中的配置写回规则文件</summary>
    public void Save()
    {
        try
        {
            PopupBlockerSettings snapshot;
            lock (_gate) snapshot = _settings;

            var directory = Path.GetDirectoryName(_rulesPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            var json = JsonSerializer.Serialize(snapshot, MiniStewJsonContext.Default.PopupBlockerSettings);
            File.WriteAllText(_rulesPath, json, Encoding.UTF8);
            FileLogger.Info($"弹窗拦截规则已保存：{_rulesPath}");
        }
        catch (Exception ex)
        {
            FileLogger.Error("保存弹窗拦截规则失败：" + _rulesPath, ex);
        }
    }

    /// <summary>重新从磁盘加载配置（外部手工编辑规则文件后调用）</summary>
    public void Reload()
    {
        var reloaded = LoadOrCreateSettings();
        lock (_gate)
        {
            _settings = reloaded;
            _recent.Clear();
        }

        FileLogger.Info($"弹窗拦截规则已重新加载，共 {reloaded.Rules.Count} 条规则");
    }

    private PopupBlockerSettings LoadOrCreateSettings()
    {
        try
        {
            if (File.Exists(_rulesPath))
            {
                var json = File.ReadAllText(_rulesPath, Encoding.UTF8);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var loaded = JsonSerializer.Deserialize(json, MiniStewJsonContext.Default.PopupBlockerSettings);
                    if (loaded is not null)
                    {
                        Normalize(loaded);
                        return loaded;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            FileLogger.Warn($"读取弹窗拦截规则失败，将使用内置默认规则：{ex.Message}", ex);
        }

        var defaults = CreateDefaultSettings();
        try
        {
            var directory = Path.GetDirectoryName(_rulesPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(
                _rulesPath,
                JsonSerializer.Serialize(defaults, MiniStewJsonContext.Default.PopupBlockerSettings),
                Encoding.UTF8);
            FileLogger.Info($"已生成默认弹窗拦截规则文件：{_rulesPath}");
        }
        catch (Exception ex)
        {
            FileLogger.Warn($"写入默认弹窗拦截规则文件失败：{ex.Message}", ex);
        }

        return defaults;
    }

    /// <summary>修正非法字段并补齐缺失的内置规则</summary>
    private static void Normalize(PopupBlockerSettings settings)
    {
        settings.Rules ??= new List<PopupRule>();
        settings.Whitelist ??= new List<PopupWhitelistEntry>();
        if (settings.MaxRecentEvents <= 0) settings.MaxRecentEvents = 200;
        settings.Mode = ParseMode(settings.Mode) == PopupBlockerMode.Block ? "Block" : "Observe";

        foreach (var rule in settings.Rules)
        {
            rule.Id = string.IsNullOrWhiteSpace(rule.Id) ? "custom-" + Guid.NewGuid().ToString("N")[..8] : rule.Id;
            rule.ProcessName ??= string.Empty;
            rule.TitleKeyword ??= string.Empty;
            rule.DisplayName = string.IsNullOrWhiteSpace(rule.DisplayName)
                ? BuildRuleName(rule.ProcessName, rule.TitleKeyword)
                : rule.DisplayName;
        }

        foreach (var entry in settings.Whitelist)
        {
            entry.ProcessName ??= string.Empty;
            entry.TitleKeyword ??= string.Empty;
            entry.Note ??= string.Empty;
        }
    }

    private static PopupBlockerSettings CreateDefaultSettings()
    {
        var settings = new PopupBlockerSettings
        {
            // 功能默认关闭：必须由用户显式开启，避免"装完就干扰"
            Enabled = false,
            Mode = "Observe"
        };

        settings.Rules.AddRange(CreateBuiltInRules());
        return settings;
    }

    /// <summary>
    /// 内置特征规则：进程名关键字 + 标题关键字双条件匹配，尽量减少误判。
    /// 用户可在 UI 中停用或删除任意内置规则。
    /// </summary>
    private static IReadOnlyList<PopupRule> CreateBuiltInRules()
    {
        return new List<PopupRule>
        {
            NewBuiltIn("builtin-2345-hotspot", "2345 系列热点弹窗", "2345", "热点"),
            NewBuiltIn("builtin-2345-news", "2345 系列资讯弹窗", "2345", "资讯"),
            NewBuiltIn("builtin-2345-recommend", "2345 系列推荐弹窗", "2345", "推荐"),
            NewBuiltIn("builtin-thunder-news", "迅雷资讯弹窗", "Thunder", "资讯"),
            NewBuiltIn("builtin-xunlei-recommend", "迅雷推荐弹窗", "Xunlei", "推荐"),
            NewBuiltIn("builtin-sogou-hotspot", "搜狗热点弹窗", "Sogou", "热点"),
            NewBuiltIn("builtin-qqbrowser-hotspot", "QQ 浏览器热点弹窗", "QQBrowser", "热点"),
            NewBuiltIn("builtin-wps-recommend", "WPS 推荐弹窗", "WPS", "推荐"),
            NewBuiltIn("builtin-popup-window", "通用弹窗进程（窗口名含 popup）", "popup", "广告"),
            NewBuiltIn("builtin-ad-popup", "通用广告弹窗进程（窗口名含 adpop）", "adpop", string.Empty)
        };
    }

    private static PopupRule NewBuiltIn(string id, string displayName, string processName, string titleKeyword)
        => new()
        {
            Id = id,
            DisplayName = displayName,
            ProcessName = processName,
            TitleKeyword = titleKeyword,
            IsBuiltIn = true,
            Enabled = true
        };

    #endregion

    #region 规则与白名单维护

    /// <summary>启用 / 停用总开关（不会自动落盘，由 UI 决定何时 Save）</summary>
    public void SetEnabled(bool enabled)
    {
        lock (_gate) _settings.Enabled = enabled;
    }

    /// <summary>设置工作模式（不会自动落盘）</summary>
    public void SetMode(PopupBlockerMode mode)
    {
        lock (_gate) _settings.Mode = mode == PopupBlockerMode.Block ? "Block" : "Observe";
    }

    /// <summary>新增自定义规则，返回新规则</summary>
    public PopupRule AddRule(string processName, string titleKeyword, string? displayName = null)
    {
        var rule = new PopupRule
        {
            Id = "custom-" + Guid.NewGuid().ToString("N")[..8],
            DisplayName = string.IsNullOrWhiteSpace(displayName)
                ? BuildRuleName(processName, titleKeyword)
                : displayName.Trim(),
            ProcessName = (processName ?? string.Empty).Trim(),
            TitleKeyword = (titleKeyword ?? string.Empty).Trim(),
            IsBuiltIn = false,
            Enabled = true
        };

        lock (_gate) _settings.Rules.Add(rule);
        return rule;
    }

    /// <summary>删除规则（内置规则不允许删除）</summary>
    public bool RemoveRule(string id)
    {
        lock (_gate)
        {
            for (var i = 0; i < _settings.Rules.Count; i++)
            {
                if (!string.Equals(_settings.Rules[i].Id, id, StringComparison.Ordinal)) continue;
                if (_settings.Rules[i].IsBuiltIn) return false;
                _settings.Rules.RemoveAt(i);
                return true;
            }
        }

        return false;
    }

    /// <summary>启用 / 停用单条规则</summary>
    public void SetRuleEnabled(string id, bool enabled)
    {
        lock (_gate)
        {
            foreach (var rule in _settings.Rules)
            {
                if (string.Equals(rule.Id, id, StringComparison.Ordinal)) rule.Enabled = enabled;
            }
        }
    }

    /// <summary>新增白名单条目</summary>
    public void AddWhitelist(string processName, string titleKeyword, string note)
    {
        lock (_gate)
        {
            _settings.Whitelist.Add(new PopupWhitelistEntry
            {
                ProcessName = (processName ?? string.Empty).Trim(),
                TitleKeyword = (titleKeyword ?? string.Empty).Trim(),
                Note = (note ?? string.Empty).Trim()
            });
        }
    }

    /// <summary>按索引移除白名单条目</summary>
    public bool RemoveWhitelistAt(int index)
    {
        lock (_gate)
        {
            if (index < 0 || index >= _settings.Whitelist.Count) return false;
            _settings.Whitelist.RemoveAt(index);
            return true;
        }
    }

    private static string BuildRuleName(string processName, string titleKeyword)
    {
        var process = string.IsNullOrWhiteSpace(processName) ? "任意进程" : processName.Trim();
        var title = string.IsNullOrWhiteSpace(titleKeyword) ? "任意标题" : titleKeyword.Trim();
        return $"{process} + {title}";
    }

    private static PopupBlockerMode ParseMode(string? mode)
        => string.Equals(mode, "Block", StringComparison.OrdinalIgnoreCase) ? PopupBlockerMode.Block : PopupBlockerMode.Observe;

    #endregion

    #region 挂钩与解挂

    /// <summary>启动监听线程（仅在启用状态下才真正挂钩）</summary>
    public bool Start()
    {
        if (_running) return true;
        if (!IsEnabled)
        {
            FileLogger.Info("弹窗拦截未启用，跳过挂钩");
            return false;
        }

        _stopRequested = false;
        _hookThread = new Thread(HookThreadProc)
        {
            IsBackground = true,
            Name = "MiniStew.PopupHook"
        };
        _hookThread.SetApartmentState(ApartmentState.STA);
        _hookThread.Start();

        // 等待挂钩完成，最多 2 秒，便于调用方立刻拿到真实状态
        var deadline = Environment.TickCount64 + 2000;
        while (Environment.TickCount64 < deadline)
        {
            if (_running || _hookThread is null || !_hookThread.IsAlive) break;
            Thread.Sleep(20);
        }

        return _running;
    }

    /// <summary>停止监听（卸载 WinEvent 钩子并退出消息循环）</summary>
    public void Stop()
    {
        if (!_running && _hookThread is null) return;

        _stopRequested = true;
        try
        {
            if (_hookThreadId != 0)
            {
                NativeMethods.PostThreadMessage(_hookThreadId, NativeMethods.WmQuit, IntPtr.Zero, IntPtr.Zero);
            }

            _hookThread?.Join(2000);
        }
        catch (Exception ex)
        {
            FileLogger.Warn("停止弹窗拦截监听失败：" + ex.Message, ex);
        }
        finally
        {
            _hookThread = null;
            _hookThreadId = 0;
            _running = false;
        }
    }

    private void HookThreadProc()
    {
        _hookThreadId = NativeMethods.GetCurrentThreadId();
        try
        {
            _callback = OnWinEvent;
            _hook = NativeMethods.SetWinEventHook(
                NativeMethods.EventObjectShow,
                NativeMethods.EventObjectShow,
                IntPtr.Zero,
                _callback,
                0,
                0,
                NativeMethods.WineventOutOfContext | NativeMethods.WineventSkipOwnProcess);

            if (_hook == IntPtr.Zero)
            {
                FileLogger.Warn("SetWinEventHook 注册失败，弹窗拦截未生效");
                return;
            }

            _running = true;
            FileLogger.Info($"弹窗拦截监听已启动（模式：{Mode}）");

            while (!_stopRequested)
            {
                var result = NativeMethods.GetMessage(out var message, IntPtr.Zero, 0, 0);
                if (result == 0 || result == -1) break;
                NativeMethods.TranslateMessage(ref message);
                NativeMethods.DispatchMessage(ref message);
            }
        }
        catch (Exception ex)
        {
            FileLogger.Error("弹窗拦截监听线程异常退出", ex);
        }
        finally
        {
            if (_hook != IntPtr.Zero)
            {
                NativeMethods.UnhookWinEvent(_hook);
                _hook = IntPtr.Zero;
            }

            _callback = null;
            _running = false;
            FileLogger.Info("弹窗拦截监听已停止");
        }
    }

    #endregion

    #region WinEvent 回调

    private void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint threadId, uint time)
    {
        if (eventType != NativeMethods.EventObjectShow) return;
        if (hwnd == IntPtr.Zero || idObject != ObjIdWindow) return;

        try
        {
            if (!NativeMethods.IsWindowVisible(hwnd)) return;
            if (!TryMarkWindow(hwnd)) return;

            NativeMethods.GetWindowThreadProcessId(hwnd, out var processId);
            if (processId == 0 || processId == (uint)Environment.ProcessId) return;

            var title = ReadWindowTitle(hwnd);
            if (title.Length == 0) return;

            var processName = ResolveProcessName((int)processId);
            if (processName.Length == 0) return;

            PopupRule? matchedRule = null;
            var blocked = false;
            var whitelisted = false;

            lock (_gate)
            {
                whitelisted = MatchesWhitelist(_settings.Whitelist, processName, title);
                if (!whitelisted)
                {
                    matchedRule = MatchRule(_settings.Rules, processName, title);
                    blocked = matchedRule is not null &&
                              _settings.Enabled &&
                              ParseMode(_settings.Mode) == PopupBlockerMode.Block;
                }
            }

            if (whitelisted || matchedRule is null) return;

            var action = blocked ? "Closed" : "Observed";
            if (blocked)
            {
                NativeMethods.PostMessage(hwnd, NativeMethods.WmClose, IntPtr.Zero, IntPtr.Zero);
            }

            var info = new PopupEventInfo(
                DateTime.Now,
                (int)processId,
                processName,
                title,
                matchedRule.Id,
                matchedRule.DisplayName,
                action);

            AppendRecent(info);
            FileLogger.Info(
                $"弹窗{(blocked ? "已拦截" : "已记录")}：进程 {processName}({processId})，标题「{title}」，规则「{matchedRule.DisplayName}」");
        }
        catch (Exception ex)
        {
            // 回调线程异常会拖垮消息循环，这里必须全部吞掉，只记录日志
            FileLogger.Debug("处理窗口显示事件失败：" + ex.Message);
        }
    }

    private bool TryMarkWindow(IntPtr hwnd)
    {
        lock (_gate)
        {
            if (!_seenWindows.Add(hwnd)) return false;
            _seenOrder.Enqueue(hwnd);
            while (_seenOrder.Count > MaxSeenWindows)
            {
                _seenWindows.Remove(_seenOrder.Dequeue());
            }

            return true;
        }
    }

    private void AppendRecent(PopupEventInfo info)
    {
        lock (_gate)
        {
            _recent.Insert(0, info);
            var limit = _settings.MaxRecentEvents > 0 ? _settings.MaxRecentEvents : 200;
            while (_recent.Count > limit) _recent.RemoveAt(_recent.Count - 1);
        }
    }

    private static string ReadWindowTitle(IntPtr hwnd)
    {
        var buffer = new StringBuilder(MaxTitleLength + 1);
        var length = NativeMethods.GetWindowText(hwnd, buffer, buffer.Capacity);
        return length > 0 ? buffer.ToString(0, length).Trim() : string.Empty;
    }

    private static string ResolveProcessName(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (!string.IsNullOrWhiteSpace(process.ProcessName)) return process.ProcessName;
        }
        catch (Exception ex)
        {
            FileLogger.Debug($"按 PID {processId} 读取进程名失败：{ex.Message}");
        }

        // 高权限进程可能拒绝 Process 访问，退回 QueryFullProcessImageName
        var handle = NativeMethods.OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero) return string.Empty;

        try
        {
            var buffer = new StringBuilder(1024);
            uint size = (uint)buffer.Capacity;
            if (!NativeMethods.QueryFullProcessImageName(handle, 0, buffer, ref size) || size == 0) return string.Empty;
            return Path.GetFileNameWithoutExtension(buffer.ToString(0, (int)size));
        }
        catch (Exception ex)
        {
            FileLogger.Debug($"按 PID {processId} 读取进程路径失败：{ex.Message}");
            return string.Empty;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static PopupRule? MatchRule(List<PopupRule> rules, string processName, string title)
    {
        foreach (var rule in rules)
        {
            if (!rule.Enabled) continue;

            var processKeyword = rule.ProcessName?.Trim() ?? string.Empty;
            var titleKeyword = rule.TitleKeyword?.Trim() ?? string.Empty;
            if (processKeyword.Length == 0 && titleKeyword.Length == 0) continue;

            if (processKeyword.Length > 0 &&
                processName.IndexOf(processKeyword, StringComparison.OrdinalIgnoreCase) < 0) continue;

            if (titleKeyword.Length > 0 &&
                title.IndexOf(titleKeyword, StringComparison.OrdinalIgnoreCase) < 0) continue;

            return rule;
        }

        return null;
    }

    private static bool MatchesWhitelist(List<PopupWhitelistEntry> whitelist, string processName, string title)
    {
        foreach (var entry in whitelist)
        {
            var processKeyword = entry.ProcessName?.Trim() ?? string.Empty;
            var titleKeyword = entry.TitleKeyword?.Trim() ?? string.Empty;

            // 两项都为空的白名单条目视为"全部放行"
            if (processKeyword.Length == 0 && titleKeyword.Length == 0) return true;

            if (processKeyword.Length > 0 &&
                processName.IndexOf(processKeyword, StringComparison.OrdinalIgnoreCase) < 0) continue;

            if (titleKeyword.Length > 0 &&
                title.IndexOf(titleKeyword, StringComparison.OrdinalIgnoreCase) < 0) continue;

            return true;
        }

        return false;
    }

    #endregion

    public void Dispose() => Stop();
}
