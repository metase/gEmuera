// EmueraContent.QuickPad.cs —— 快捷面板「固定按键」模式的内容渲染域（三态改造 T2）。
//
// 上游基线：dev @ 9131667（1.11-dev）。迁移时先 grep QUICKPAD-3MODE 找接线点。
//
// 设计要点（为什么这么做）：
// 1. 只按【编号】认领，名称完全不参与判定——eraTW 里同一个编号可能叫「移动」也可能叫
//    「散步」，但功能相同；按名称匹配会在改名后漏认。
// 2. 按钮文字直接复用真实 caption（含编号与当前名称），不做裁剪：这样既满足「同时显示
//    编号和名称」，又让「编号列表撞号」这种误认变得肉眼可见（显示的是「[0] 红茶」而不是
//    「是」），不会静默点错。
// 3. 提交的 code 来自真实按钮的 Inputs，与玩家手点完全一致，零语义漂移。
// 4. 采集复用 CollectCurrentGenerationQuickButtonGroups()，不另写扫描逻辑，避免与
//    Auto 模式的两套采集漂移。
// 5. 走签名缓存：同一批按钮不重建控件，只更新代际，避免每次刷新都闪烁重排。

using Godot;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

public partial class EmueraContent
{
	// 固定按键的编号白名单：0/1/2 是询问框选项，400/405/410/811 是 eraTW 高频指令。
	// 顺序即面板中的排列顺序（玩家手指有肌肉记忆，位置必须稳定）。
	static readonly int[] FixedQuickIds = { 0, 1, 2, 400, 405, 410, 811 };

	// 半角 []（）与全角 ［］（）都要认；编号可能出现在 caption 前部或后部。
	static readonly Regex QuickIdPattern = new(
		@"(?:\[|［)\s*(\d{1,4})\s*(?:\]|］)",
		RegexOptions.Compiled);

	// 固定模式的渲染签名与代际缓存（与 Auto 模式的 quickRendered* 分离，互不干扰）。
	string quickFixedSignature = "";
	int quickFixedGeneration = -1;
	int quickFixedRevision = -1;

	/// <summary>
	/// 按当前模式刷新快捷面板：Off 隐藏、Fixed 渲染固定按键、Auto 交给原有逻辑。
	/// 由 SetLastButtonGeneration 在非 Auto 分支调用（QUICKPAD-3MODE 1/3）。
	/// </summary>
	void RebuildFixedQuickPad()
	{
		if (quickButtons == null)
			return;

		// Off：面板一律不可见。这里同时清签名，避免下次切回 Fixed 时把旧签名误判成「内容没变」。
		if (QuickButtons.ConfiguredMode != QuickButtons.QuickPadMode.Fixed)
		{
			quickFixedSignature = "";
			quickFixedGeneration = -1;
			quickFixedRevision = -1;
			quickButtons.HidePad();
			return;
		}

		// 没有可用代际（例如尚未渲染任何按钮）：不显示空面板。
		if (lastButtonGeneration < 0)
		{
			ClearFixedQuickPad();
			return;
		}

		var picked = CollectFixedQuickEntries();
		if (picked.Count == 0)
		{
			ClearFixedQuickPad();
			return;
		}

		string signature = BuildFixedSignature(picked);

		// 内容没变：只更新代际（按钮里的 input_generation 必须跟着当前代际走，
		// 否则点击会被 SubmitQuickButtonInput 的代际守卫当成旧按钮丢弃）。
		if (signature == quickFixedSignature)
		{
			if (quickFixedGeneration != lastButtonGeneration)
				quickButtons.UpdateButtonGeneration(lastButtonGeneration);
			quickFixedGeneration = lastButtonGeneration;
			quickFixedRevision = displayRevision;
			EnsureQuickPadVisible();
			return;
		}

		quickButtons.BeginBatch();
		try
		{
			quickButtons.Clear();
			for (int i = 0; i < picked.Count; i++)
				quickButtons.AddButton(picked[i].text, picked[i].color, picked[i].code, lastButtonGeneration);
		}
		finally
		{
			quickButtons.EndBatch();
		}

		quickFixedSignature = signature;
		quickFixedGeneration = lastButtonGeneration;
		quickFixedRevision = displayRevision;
		EnsureQuickPadVisible();
	}

	/// <summary>收集当前代际里命中编号白名单的按钮（同编号只取第一个）。</summary>
	List<(string text, Godot.Color color, string code)> CollectFixedQuickEntries()
	{
		var picked = new List<(string text, Godot.Color color, string code)>();
		var seenIds = new HashSet<int>();

		var groups = CollectCurrentGenerationQuickButtonGroups();
		for (int g = 0; g < groups.Count; g++)
		{
			var buttons = groups[g].buttons;
			for (int i = 0; i < buttons.Count; i++)
			{
				string caption = buttons[i].text;
				if (string.IsNullOrWhiteSpace(caption))
					continue;

				Match match = QuickIdPattern.Match(caption);
				if (!match.Success)
					continue;
				if (!int.TryParse(match.Groups[1].Value, out int id))
					continue;
				if (System.Array.IndexOf(FixedQuickIds, id) < 0)
					continue;

				// 同编号重复出现时只保留第一个，避免同一指令占两格。
				if (!seenIds.Add(id))
				{
					GenericUtils.Warn(EmueraLogCategory.UI,
						() => "[QUICKPAD] 固定按键编号重复，已保留首个：" + id);
					continue;
				}

				// 显示原 caption（去掉首尾空白）：同时含编号与当前名称。
				picked.Add((caption.Trim(), buttons[i].color, buttons[i].code));
			}
		}

		// 按固定编号顺序排序，保证按钮位置稳定。
		picked.Sort((a, b) => FixedQuickRank(a.text).CompareTo(FixedQuickRank(b.text)));
		return picked;
	}

	/// <summary>caption → 固定编号的序号；认不出时排到最后（正常不会发生）。</summary>
	static int FixedQuickRank(string caption)
	{
		Match match = QuickIdPattern.Match(caption);
		if (match.Success && int.TryParse(match.Groups[1].Value, out int id))
		{
			int index = System.Array.IndexOf(FixedQuickIds, id);
			if (index >= 0)
				return index;
		}
		return int.MaxValue;
	}

	static string BuildFixedSignature(List<(string text, Godot.Color color, string code)> entries)
	{
		var sb = new StringBuilder();
		sb.Append("fixed|");
		for (int i = 0; i < entries.Count; i++)
		{
			sb.Append(entries[i].text).Append('\u0001')
				.Append(entries[i].code).Append('\u0002');
		}
		return sb.ToString();
	}

	/// <summary>清空面板并复位缓存；面板本身保持隐藏（没有内容就不该占用屏幕）。</summary>
	void ClearFixedQuickPad()
	{
		quickFixedSignature = "";
		quickFixedGeneration = -1;
		quickFixedRevision = -1;
		if (quickButtons == null)
			return;
		quickButtons.BeginBatch();
		try
		{
			quickButtons.Clear();
		}
		finally
		{
			quickButtons.EndBatch();
		}
		quickButtons.HidePad();
		UpdateSystemButtonVisuals();
	}

	/// <summary>固定模式下只要认领到按钮就保证面板可见（玩家选到「固定」就是想看到它）。</summary>
	void EnsureQuickPadVisible()
	{
		if (quickButtons == null || quickButtons.IsShow)
			return;
		quickButtons.ShowPad();
		UpdateSystemButtonVisuals();
	}
}
