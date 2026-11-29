// EmueraContent.ContentScaleMemory.cs —— 画面内容缩放（菜单「缩放」/双指捏合）的按游戏记忆。
//
// 背景（2026-11-29 用户需求）：快捷菜单右数第三项的「画幅缩放」没有记忆功能，每次进游戏都要
// 重新调。要求按游戏记住比例，下次自动恢复。
//
// 设计取舍：
// 1. 存储走 user://settings.cfg 的新节 [GameContentScale]，键 = 游戏目录名（小写）。
//    用户明确「根据名称识别」，所以用目录名而不是完整路径——同一份游戏换盘符/换父目录仍能命中。
//    不同游戏同名会互相覆盖，这是名称识别的固有代价，已在方案里记为已知限制。
// 2. 恢复时把 contentScaleUserAdjusted 置 true：移动端 ApplyOrientationAwareScale 会自动
//    fit 到安全区，若不清标记，用户存下的比例下一帧就被 fit 覆盖，等于没记忆。
// 3. 写盘分强制与节流两种：菜单点了滑块（离散操作）立刻写；双指捏合是逐帧事件，
//    用 600ms + 0.001 阈值节流，避免每帧写一次 ConfigFile 卡顿。
// 4. 只记「用户改过的」比例：contentScaleUserAdjusted 为 false 时不动盘，避免把平台的
//    自动 fit 结果当作用户偏好存下来。

using Godot;
using System;

public partial class EmueraContent
{
	const string ScaleMemoryPath = "user://settings.cfg";
	const string ScaleMemorySection = "GameContentScale";
	const float ScaleMemoryEpsilon = 0.001f;
	const ulong ScaleMemoryThrottleMs = 600;

	float lastSavedContentScale = -1.0f;
	ulong lastContentScaleSaveTick;
	bool contentScaleRestoreAttempted;

	/// <summary>当前游戏的记忆键：游戏目录名（小写）。取不到目录时返回空串表示不记忆。</summary>
	static string CurrentGameScaleKey()
	{
		string dir = MinorShift.Emuera.Program.ExeDir;
		if (string.IsNullOrWhiteSpace(dir))
			return "";
		string trimmed = dir.TrimEnd('/', '\\');
		int index = trimmed.LastIndexOfAny(new[] { '/', '\\' });
		string name = index >= 0 ? trimmed.Substring(index + 1) : trimmed;
		return string.IsNullOrWhiteSpace(name) ? "" : name.ToLowerInvariant();
	}

	/// <summary>
	/// 每次进入游戏后<b>轮询一次</b>恢复逻辑：Program.ExeDir 要等核心装载游戏才就绪，
	/// 在 _Ready 里取不到目录名（2026-11-29 实测：settings.cfg 已写入但重启不恢复）。
	/// 拿到目录名并尝试过一次后就置 attempted，不再轮询。
	/// </summary>
	public void TickContentScaleRestore()
	{
		if (contentScaleRestoreAttempted)
			return;

		string key = CurrentGameScaleKey();
		if (key.Length == 0)
			return;                        // 游戏目录还没就绪，下一帧再试

		contentScaleRestoreAttempted = true;

		var cfg = new ConfigFile();
		if (cfg.Load(ScaleMemoryPath) != Error.Ok)
			return;
		if (!cfg.HasSectionKey(ScaleMemorySection, key))
			return;

		float saved = (float)(double)cfg.GetValue(ScaleMemorySection, key, 1.0);
		saved = ClampContentScale(saved);
		QuickPadTrace("[SCALE] restore key=" + key + " saved=" + saved.ToString("0.###")
			+ " current=" + contentScale.ToString("0.###") + " userAdjusted=" + contentScaleUserAdjusted);

		// 已经是用户手动设过的同一比例时不重复应用（避免打断当前交互）。
		if (contentScaleUserAdjusted && Mathf.Abs(saved - contentScale) < ScaleMemoryEpsilon)
			return;

		ApplyContentScaleValue(saved);
		// 关键：标记为用户调整，阻止移动端自动 fit 在下一帧把比例改回去。
		contentScaleUserAdjusted = true;
		ApplyContentScaleTransform();
		lastSavedContentScale = contentScale;
	}

	/// <summary>兼容入口：立即尝试一次恢复（供外部显式调用）。</summary>
	public void RestoreSavedContentScale()
	{
		TickContentScaleRestore();
	}

	/// <summary>把当前比例写进记忆（force=true 用于离散操作，false 用于捏合节流）。</summary>
	void PersistContentScale(float scale, bool force)
	{
		if (!contentScaleUserAdjusted)
			return;

		string key = CurrentGameScaleKey();
		if (key.Length == 0)
			return;

		if (!force)
		{
			if (Mathf.Abs(scale - lastSavedContentScale) < ScaleMemoryEpsilon)
				return;
			ulong now = Time.GetTicksMsec();
			if (lastContentScaleSaveTick != 0 && now - lastContentScaleSaveTick < ScaleMemoryThrottleMs)
				return;
			lastContentScaleSaveTick = now;
		}

		var cfg = new ConfigFile();
		cfg.Load(ScaleMemoryPath);
		cfg.SetValue(ScaleMemorySection, key, Mathf.Round(scale * 1000.0f) / 1000.0f);
		cfg.Save(ScaleMemoryPath);
		lastSavedContentScale = scale;
	}
}
