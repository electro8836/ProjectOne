using System.IO;
using UnityEngine;
using ProjectOne.Localizing;
using ProjectOne.Utils;

namespace ProjectOne.Settings
{
	// 게임 옵션 관리 — JSON 파일(persistentDataPath/settings.json)로 로드/저장하는 순수 C# 싱글톤.
	// 옵션 변경은 Set* 로만 — 즉시 저장 + 변경 이벤트 발행. 설정 UI 는 이 API 만 호출하면 된다.
	public sealed class SettingsManager : Singleton<SettingsManager>
	{
		const string FileName = "settings.json";

		GameSettingsData _data;

		// 플레이어(내 캐릭터) 스킬 인디케이터 표시 여부 변경 알림
		public event System.Action<bool> PlayerSkillIndicatorChanged;

		// 조이스틱 유동성(floating) 사용 여부 변경 알림
		public event System.Action<bool> FloatingJoystickChanged;

		// 기본공격 사거리 원 표시 여부 변경 알림
		public event System.Action<bool> AttackRangeCircleChanged;

		// 궁극기 자동 사용 여부 변경 알림
		public event System.Action<bool> UltimateAutoChanged;

		// 자동전투 여부 변경 알림
		public event System.Action<bool> AutoBattleChanged;

		public SettingsManager()
		{
		}

		static string FilePath => Path.Combine(Application.persistentDataPath, FileName);

		public bool ShowPlayerSkillIndicator
		{
			get
			{
				EnsureLoaded();
				return _data.showPlayerSkillIndicator;
			}
		}

		public void SetShowPlayerSkillIndicator(bool enabled)
		{
			EnsureLoaded();
			if (_data.showPlayerSkillIndicator == enabled)
			{
				return;
			}

			_data.showPlayerSkillIndicator = enabled;
			Save();
			if (PlayerSkillIndicatorChanged != null)
			{
				PlayerSkillIndicatorChanged(enabled);
			}
		}

		public bool ShowAttackRangeCircle
		{
			get
			{
				EnsureLoaded();
				return _data.showAttackRangeCircle;
			}
		}

		public void SetShowAttackRangeCircle(bool enabled)
		{
			EnsureLoaded();
			if (_data.showAttackRangeCircle == enabled)
			{
				return;
			}

			_data.showAttackRangeCircle = enabled;
			Save();
			if (AttackRangeCircleChanged != null)
			{
				AttackRangeCircleChanged(enabled);
			}
		}

		public bool UseFloatingJoystick
		{
			get
			{
				EnsureLoaded();
				return _data.useFloatingJoystick;
			}
		}

		public void SetUseFloatingJoystick(bool enabled)
		{
			EnsureLoaded();
			if (_data.useFloatingJoystick == enabled)
			{
				return;
			}

			_data.useFloatingJoystick = enabled;
			Save();
			if (FloatingJoystickChanged != null)
			{
				FloatingJoystickChanged(enabled);
			}
		}

		public bool UseUltimateAuto
		{
			get
			{
				EnsureLoaded();
				return _data.useUltimateAuto;
			}
		}

		public void SetUseUltimateAuto(bool enabled)
		{
			EnsureLoaded();
			if (_data.useUltimateAuto == enabled)
			{
				return;
			}

			_data.useUltimateAuto = enabled;
			Save();
			if (UltimateAutoChanged != null)
			{
				UltimateAutoChanged(enabled);
			}
		}

		public bool UseAutoBattle
		{
			get
			{
				EnsureLoaded();
				return _data.useAutoBattle;
			}
		}

		public void SetUseAutoBattle(bool enabled)
		{
			EnsureLoaded();
			if (_data.useAutoBattle == enabled)
			{
				return;
			}

			_data.useAutoBattle = enabled;
			Save();
			if (AutoBattleChanged != null)
			{
				AutoBattleChanged(enabled);
			}
		}

		public bool ShowDamageNumbers
		{
			get
			{
				EnsureLoaded();
				return _data.showDamageNumbers;
			}
		}

		public void SetShowDamageNumbers(bool enabled)
		{
			EnsureLoaded();
			if (_data.showDamageNumbers == enabled)
			{
				return;
			}

			_data.showDamageNumbers = enabled;
			Save();
		}

		public bool UseCameraShake
		{
			get
			{
				EnsureLoaded();
				return _data.useCameraShake;
			}
		}

		public void SetUseCameraShake(bool enabled)
		{
			EnsureLoaded();
			if (_data.useCameraShake == enabled)
			{
				return;
			}

			_data.useCameraShake = enabled;
			Save();
		}

		public int FrameRate
		{
			get
			{
				EnsureLoaded();
				return _data.frameRate;
			}
		}

		public void SetFrameRate(int frameRate)
		{
			EnsureLoaded();
			if (_data.frameRate == frameRate)
			{
				return;
			}

			_data.frameRate = frameRate;
			Save();
			ApplyFrameRate();
		}

		// 부팅 때와 방치 모드가 끝났을 때도 부른다.
		public void ApplyFrameRate()
		{
			Application.targetFrameRate = FrameRate;
		}

		// 화면 언어. 고른 적이 없으면 기기 언어다.
		public GameLanguage Language
		{
			get
			{
				EnsureLoaded();
				return (_data.language == GameLanguage.None) ? Loc.GetDeviceLanguage() : _data.language;
			}
		}

		// 저장만 한다 — 화면에는 타이틀에 다시 들어갈 때 반영된다.
		// 설정 화면은 이것 대신 DataLoadState.ChangeLanguageAsync 를 부른다(저장 + 타이틀 이동).
		public void SetLanguage(GameLanguage language)
		{
			EnsureLoaded();
			if (_data.language == language)
			{
				return;
			}

			_data.language = language;
			Save();
		}

		// 로드 전 접근 시 NRE 방지용 안전망 — 정상 경로는 BootState 의 명시적 Load
		void EnsureLoaded()
		{
			if (_data == null)
			{
				Load();
			}
		}

		// 파일이 있으면 읽어서 역직렬화, 없으면 기본값. BootState 등에서 명시적으로 1회 호출.
		public void Load()
		{
			string path = FilePath;
			if (File.Exists(path) == true)
			{
				string json = File.ReadAllText(path);
				_data = JsonUtility.FromJson<GameSettingsData>(json);
			}

			if (_data == null)
			{
				_data = new GameSettingsData();
			}
		}

		void Save()
		{
			string json = JsonUtility.ToJson(_data, true);
			File.WriteAllText(FilePath, json);
		}
	}
}
