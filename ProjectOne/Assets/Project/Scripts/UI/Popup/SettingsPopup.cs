using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Audio;
using ProjectOne.Flow;
using ProjectOne.Localizing;
using ProjectOne.Settings;

namespace ProjectOne.UI
{
	// 설정 팝업(UIPrefab_SettingsPopup, UI Toolkit). 레이아웃은 UIToolkit/Popups/Settings/SettingsPopup.uxml.
	// 바꾸는 즉시 저장·적용한다. 값은 소리는 AudioManager, 나머지는 SettingsManager 가 갖고 있고 이 화면은 보여 주고 넘기기만 한다.
	// 언어만 확인을 받는다 — 타이틀로 돌아가 다시 로그인해야 하기 때문이다.
	public sealed class SettingsPopup : UIPopup<NoResult, NoResult>
	{
		private const string SwitchOnClass = "settings-switch--on";
		private const string ChoiceOnClass = "settings-choice__item--on";

		private Label _masterValue;
		private Label _bgmValue;
		private Label _sfxValue;

		private Button _joystickFixed;
		private Button _ultimateAuto;
		private Button _attackRange;
		private Button _skillRange;
		private Button _damageNumber;
		private Button _cameraShake;

		private Button _frame30;
		private Button _frame60;
		private Button _korean;
		private Button _japanese;
		private Button _english;

		protected override void OnBind(VisualElement root)
		{
			ScrollView scroll = root.Q<ScrollView>("scroll");
			scroll.AddManipulator(new ScrollDragManipulator(scroll));

			_masterValue = root.Q<Label>("master-value");
			_bgmValue = root.Q<Label>("bgm-value");
			_sfxValue = root.Q<Label>("sfx-value");
			bindVolume(root.Q<SliderInt>("master"), _masterValue, AudioManager.Instance.GetMasterVolume()).RegisterValueChangedCallback(onMasterChanged);
			bindVolume(root.Q<SliderInt>("bgm"), _bgmValue, AudioManager.Instance.GetBGMVolume()).RegisterValueChangedCallback(onBgmChanged);
			bindVolume(root.Q<SliderInt>("sfx"), _sfxValue, AudioManager.Instance.GetSFXVolume()).RegisterValueChangedCallback(onSfxChanged);

			_joystickFixed = root.Q<Button>("joystick-fixed");
			_ultimateAuto = root.Q<Button>("ultimate-auto");
			_attackRange = root.Q<Button>("attack-range");
			_skillRange = root.Q<Button>("skill-range");
			_damageNumber = root.Q<Button>("damage-number");
			_cameraShake = root.Q<Button>("camera-shake");
			_joystickFixed.clicked += onJoystickFixedClicked;
			_ultimateAuto.clicked += onUltimateAutoClicked;
			_attackRange.clicked += onAttackRangeClicked;
			_skillRange.clicked += onSkillRangeClicked;
			_damageNumber.clicked += onDamageNumberClicked;
			_cameraShake.clicked += onCameraShakeClicked;

			_frame30 = root.Q<Button>("frame-30");
			_frame60 = root.Q<Button>("frame-60");
			_frame30.clicked += onFrame30Clicked;
			_frame60.clicked += onFrame60Clicked;

			_korean = root.Q<Button>("language-ko");
			_japanese = root.Q<Button>("language-ja");
			_english = root.Q<Button>("language-en");
			_korean.clicked += onKoreanClicked;
			_japanese.clicked += onJapaneseClicked;
			_english.clicked += onEnglishClicked;

			root.Q<Label>("version").text = Application.version;
			root.Q<Button>("open-source").clicked += onOpenSourceClicked;

			root.Q<Button>("close").clicked += onCloseClicked;
			root.Q("dim").RegisterCallback<ClickEvent>(onDimClicked);
		}

		// 막대를 끄는 동안은 값만 바꾸고, 기기 저장은 창을 닫을 때 한 번 한다.
		protected override void OnDestroy()
		{
			PlayerPrefs.Save();
			base.OnDestroy();
		}

		protected override void OnShow(NoResult args)
		{
			refreshSwitches();
			refreshChoices();
		}

		// ── 표시 ──────────────────────────────────────────────────────

		private static SliderInt bindVolume(SliderInt slider, Label value, float volume)
		{
			int percent = Mathf.RoundToInt(volume * 100f);
			slider.SetValueWithoutNotify(percent);
			value.text = percent.ToString();
			return slider;
		}

		private void refreshSwitches()
		{
			SettingsManager settings = SettingsManager.Instance;
			_joystickFixed.EnableInClassList(SwitchOnClass, settings.UseFloatingJoystick == false);
			_ultimateAuto.EnableInClassList(SwitchOnClass, settings.UseUltimateAuto);
			_attackRange.EnableInClassList(SwitchOnClass, settings.ShowAttackRangeCircle);
			_skillRange.EnableInClassList(SwitchOnClass, settings.ShowPlayerSkillIndicator);
			_damageNumber.EnableInClassList(SwitchOnClass, settings.ShowDamageNumbers);
			_cameraShake.EnableInClassList(SwitchOnClass, settings.UseCameraShake);
		}

		private void refreshChoices()
		{
			SettingsManager settings = SettingsManager.Instance;
			_frame30.EnableInClassList(ChoiceOnClass, settings.FrameRate == 30);
			_frame60.EnableInClassList(ChoiceOnClass, settings.FrameRate == 60);
			_korean.EnableInClassList(ChoiceOnClass, settings.Language == GameLanguage.Korean);
			_japanese.EnableInClassList(ChoiceOnClass, settings.Language == GameLanguage.Japanese);
			_english.EnableInClassList(ChoiceOnClass, settings.Language == GameLanguage.English);
		}

		// ── 소리 ──────────────────────────────────────────────────────

		private void onMasterChanged(ChangeEvent<int> evt)
		{
			AudioManager.Instance.SetMasterVolume(evt.newValue / 100f);
			_masterValue.text = evt.newValue.ToString();
		}

		private void onBgmChanged(ChangeEvent<int> evt)
		{
			AudioManager.Instance.SetBGMVolume(evt.newValue / 100f);
			_bgmValue.text = evt.newValue.ToString();
		}

		private void onSfxChanged(ChangeEvent<int> evt)
		{
			AudioManager.Instance.SetSFXVolume(evt.newValue / 100f);
			_sfxValue.text = evt.newValue.ToString();
		}

		// ── 전투 ──────────────────────────────────────────────────────

		private void onJoystickFixedClicked()
		{
			SettingsManager.Instance.SetUseFloatingJoystick(SettingsManager.Instance.UseFloatingJoystick == false);
			refreshSwitches();
		}

		private void onUltimateAutoClicked()
		{
			SettingsManager.Instance.SetUseUltimateAuto(SettingsManager.Instance.UseUltimateAuto == false);
			refreshSwitches();
		}

		private void onAttackRangeClicked()
		{
			SettingsManager.Instance.SetShowAttackRangeCircle(SettingsManager.Instance.ShowAttackRangeCircle == false);
			refreshSwitches();
		}

		private void onSkillRangeClicked()
		{
			SettingsManager.Instance.SetShowPlayerSkillIndicator(SettingsManager.Instance.ShowPlayerSkillIndicator == false);
			refreshSwitches();
		}

		private void onDamageNumberClicked()
		{
			SettingsManager.Instance.SetShowDamageNumbers(SettingsManager.Instance.ShowDamageNumbers == false);
			refreshSwitches();
		}

		private void onCameraShakeClicked()
		{
			SettingsManager.Instance.SetUseCameraShake(SettingsManager.Instance.UseCameraShake == false);
			refreshSwitches();
		}

		// ── 화면 · 언어 ───────────────────────────────────────────────

		private void onFrame30Clicked()
		{
			SettingsManager.Instance.SetFrameRate(30);
			refreshChoices();
		}

		private void onFrame60Clicked()
		{
			SettingsManager.Instance.SetFrameRate(60);
			refreshChoices();
		}

		private void onKoreanClicked()
		{
			changeLanguageAsync(GameLanguage.Korean, destroyCancellationToken).Forget();
		}

		private void onJapaneseClicked()
		{
			changeLanguageAsync(GameLanguage.Japanese, destroyCancellationToken).Forget();
		}

		private void onEnglishClicked()
		{
			changeLanguageAsync(GameLanguage.English, destroyCancellationToken).Forget();
		}

		private static async UniTaskVoid changeLanguageAsync(GameLanguage language, CancellationToken ct)
		{
			if (SettingsManager.Instance.Language == language)
			{
				return;
			}

			CommonPopupData data;
			data.title = Loc.Get(Localization.Settings_Language);
			data.desc = Loc.Get(Localization.Settings_LanguageConfirm);
			data.button1Text = Loc.Get(Localization.Common_Cancel);
			data.button2Text = Loc.Get(Localization.Common_Confirm);
			data.isDanger = false;

			CommonPopupResult result = await UIManager.Instance.ShowCommonPopupAsync(data, ct);
			if (result == CommonPopupResult.Button2)
			{
				await DataLoadState.ChangeLanguageAsync(language);
			}
		}

		// ── 정보 · 닫기 ───────────────────────────────────────────────

		private void onOpenSourceClicked()
		{
			UIManager.Instance.ShowPopupAsync<OpenSourcePopup, NoResult, NoResult>(UIPopupId.OpenSource, default, destroyCancellationToken).Forget();
		}

		private void onCloseClicked()
		{
			Close(default);
		}

		private void onDimClicked(ClickEvent evt)
		{
			Close(default);
		}
	}
}
