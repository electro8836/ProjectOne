using UnityEngine.UIElements;
using EDT;
using ProjectOne.Shared;

namespace ProjectOne.UI
{
	// 방 변이 표시 도우미 (월드진행 설계 4.7) — 격자 칸 · 방 정보 팝업 · 필드 정보 판이 같이 쓴다.
	// 위험도는 점(채운 점 = 위험도, 전체 = 위험도 행 수)으로 그린다. 점 모양은 각 화면 USS 의 .mutation-pip · .mutation-pip--on.
	public static class RoomMutationView
	{
		// 위험도 점을 parent 에 다시 만든다.
		public static void BuildPips(VisualElement parent, int risk)
		{
			parent.Clear();
			int max = Table_RoomMutationRisk.All().Count;
			for (int i = 1; i <= max; i++)
			{
				VisualElement pip = new VisualElement();
				pip.AddToClassList("mutation-pip");
				pip.EnableInClassList("mutation-pip--on", i <= risk);
				pip.pickingMode = PickingMode.Ignore;
				parent.Add(pip);
			}
		}

		// 바인딩 보상 배율 글자 — 1500 → "×1.5", 2000 → "×2"
		public static string FormatMultiplier(int permille)
		{
			if (permille % RoomMutationRules.NoMultiplier == 0)
			{
				return "×" + (permille / RoomMutationRules.NoMultiplier).ToString();
			}

			return "×" + (permille / (float)RoomMutationRules.NoMultiplier).ToString("0.##");
		}
	}
}
