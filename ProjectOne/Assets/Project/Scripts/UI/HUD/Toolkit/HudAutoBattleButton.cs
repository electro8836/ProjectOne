using UnityEngine.UIElements;
using ProjectOne.Settings;

namespace ProjectOne.UI
{
	// 자동전투 버튼 (메인컨셉 설계 5-1) — 궁극기 바로 아래. 누르면 켜고 끄고, 설정에 저장된다.
	public sealed class HudAutoBattleButton
	{
		private readonly Button _button;

		public HudAutoBattleButton(VisualElement root)
		{
			_button = root.Q<Button>("auto-battle");
			_button.clicked += onClicked;

			SettingsManager.Instance.AutoBattleChanged += onAutoBattleChanged;
			onAutoBattleChanged(SettingsManager.Instance.UseAutoBattle);
		}

		public void Dispose()
		{
			SettingsManager.Instance.AutoBattleChanged -= onAutoBattleChanged;
		}

		private void onClicked()
		{
			SettingsManager.Instance.SetUseAutoBattle(SettingsManager.Instance.UseAutoBattle == false);
		}

		private void onAutoBattleChanged(bool enabled)
		{
			_button.EnableInClassList("auto-battle--on", enabled);
		}
	}
}
