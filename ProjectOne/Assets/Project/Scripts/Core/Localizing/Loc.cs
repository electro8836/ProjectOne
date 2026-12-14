using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;

namespace ProjectOne.Localizing
{
	// 화면 문구 조회 (다국어_설계.md). 문구 원본은 Shared/XLS/Localization.xlsx 다.
	//
	//  - 코드 문구: Loc.Get(Localization.키) / Loc.Format(Localization.키, 값…)
	//  - 화면(UXML) 문구: text="#키" 로 적어 두면 화면을 만들 때 LocalizeTree 가 바꾼다
	//  - 다른 테이블의 Name·Desc 등: 칸에 Localization ID 가 들어 있다 — Loc.Get(row.Name)
	//
	// 언어는 Apply 때 한 번 정해지고 문구는 그때 배열로 펼쳐 둔다. Get 은 배열 조회라 부담이 없다.
	// 번역이 비어 있으면 한국어를 보여 준다.
	public static class Loc
	{
		private const char KeyPrefix = '#';

		// Localization 값 → 현재 언어 문구
		private static string[] _texts = new string[0];

		// UXML 키 이름 → Localization
		private static readonly Dictionary<string, Localization> _keys = new Dictionary<string, Localization>();

		public static GameLanguage Language { get; private set; }

		public static string Get(Localization key)
		{
			int index = (int)key;
			if (index <= 0 || index >= _texts.Length)
			{
				return string.Empty;
			}

			return _texts[index];
		}

		public static string Format(Localization key, object arg0)
		{
			return string.Format(Get(key), arg0);
		}

		public static string Format(Localization key, object arg0, object arg1)
		{
			return string.Format(Get(key), arg0, arg1);
		}

		public static string Format(Localization key, object arg0, object arg1, object arg2)
		{
			return string.Format(Get(key), arg0, arg1, arg2);
		}

		public static string Format(Localization key, params object[] args)
		{
			return string.Format(Get(key), args);
		}

		// 유저가 고르지 않았을 때 쓸 언어. 지원하지 않는 언어의 기기는 영어로 시작한다.
		public static GameLanguage GetDeviceLanguage()
		{
			switch (Application.systemLanguage)
			{
				case SystemLanguage.Korean:
					return GameLanguage.Korean;
				case SystemLanguage.Japanese:
					return GameLanguage.Japanese;
				default:
					return GameLanguage.English;
			}
		}

		// 테이블 로드 뒤에 부른다. 문구를 들고 있는 카탈로그(QuestCatalog 대사)보다 먼저여야 한다.
		// 이미 그 언어면 아무것도 하지 않고 false 를 돌려준다.
		public static bool Apply(GameLanguage language)
		{
			if (Language == language)
			{
				return false;
			}

			Language = language;

			int missing = buildTexts();
			if (missing > 0)
			{
				Debug.LogWarning($"[Loc] {language} 번역이 없는 문구 {missing}개 — 한국어로 표시합니다. 목록은 localization.py check --missing 으로 봅니다.");
			}

			return true;
		}

		// 화면에 적힌 "#키" 를 문구로 바꾼다. 레이아웃을 만든 직후 한 번 부른다.
		public static void LocalizeTree(VisualElement root)
		{
			TextElement element = root as TextElement;
			if (element != null && string.IsNullOrEmpty(element.text) == false && element.text[0] == KeyPrefix)
			{
				Localization key;
				if (_keys.TryGetValue(element.text.Substring(1), out key) == true)
				{
					element.text = Get(key);
				}
				else
				{
					Debug.LogError($"[Loc] Localization 에 없는 키입니다: {element.text}");
				}
			}

			int count = root.hierarchy.childCount;
			for (int i = 0; i < count; i++)
			{
				LocalizeTree(root.hierarchy[i]);
			}
		}

		private static int buildTexts()
		{
			Dictionary<Localization, Table_Localization.Row> all = Table_Localization.All();
			_texts = new string[all.Count + 1];
			_keys.Clear();

			int missing = 0;
			Dictionary<Localization, Table_Localization.Row>.Enumerator e = all.GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_Localization.Row row = e.Current.Value;
				string text = select(row.Ko, row.Ja, row.En);
				if (string.IsNullOrEmpty(text) == true)
				{
					text = row.Ko;
					missing++;
				}

				_texts[(int)row.ID] = text;
				_keys[row.ID.ToString()] = row.ID;
			}

			return missing;
		}

		private static string select(string korean, string japanese, string english)
		{
			switch (Language)
			{
				case GameLanguage.Japanese:
					return japanese;
				case GameLanguage.English:
					return english;
				default:
					return korean;
			}
		}
	}
}
