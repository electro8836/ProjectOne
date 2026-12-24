using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using UnityEngine;
using ProjectOne.Unit;
using ProjectOne.Unit.Stats;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 스탯 슬롯 1칸 렌더 데이터 — Presenter 가 계산해 View 에 넘긴다(View 는 그리기만).
	public struct StatSlotData
	{
		public string iconAddress;
		public string name;
		public string value;
		public bool isZero;
	}

	// 스탯 팝업 Presenter — 어떤 스탯을 어떤 문구로 보여줄지 정한다.
	//
	// 표시 대상은 Stat 테이블의 Display 컬럼이 소유한다(코드에 목록을 두면 테이블과 어긋난다).
	// 값은 히어로의 최종 스탯이라 장비·마스터리가 모두 반영된 결과다.
	public sealed class StatPopupPresenter : Presenter<StatPopup>
	{
		// 상한에 걸린 스탯 — 적용 값은 금색, 모은 값은 작은 회색 (지침 3.2)
		private const string CapColor = "#FFD447";
		private const string OverColor = "#9A9FB4";

		// 카테고리별 렌더 버퍼 — 표시 대상이 고정이라 매번 같은 리스트를 다시 채운다.
		private readonly List<Table_Stat.Row> _rows = new List<Table_Stat.Row>();
		private readonly List<StatSlotData> _offensive = new List<StatSlotData>();
		private readonly List<StatSlotData> _defensive = new List<StatSlotData>();
		private readonly List<StatSlotData> _utility = new List<StatSlotData>();

		public async UniTask ShowAsync(CancellationToken ct)
		{
			StatContainer stats = findHeroStats();
			if (stats == null)
			{
				// 히어로가 없으면 보여줄 값 자체가 없다 — 빈 팝업 대신 로그를 남기고 그대로 연다.
				Debug.LogError("[StatPopupPresenter] 히어로를 찾지 못했습니다 — 스탯을 표시할 수 없습니다.");
			}

			build(stats);

			await view.RenderAsync(_offensive, _defensive, _utility, ct);

			view.Reveal();
		}

		// ── 내부 ──────────────────────────────────────────────────────────

		// 스탯 팝업은 장비창 위에서만 열린다. 장비창은 필드에서 열리고 씬을 옮겨도 살아 있으므로
		// (NavigationBar 의 표시 컨텍스트), 씬을 가로질러 사는 UnitManager 를 본다
		// — 부모 화면인 EquipmentPresenter.findAliveHero 와 같은 방식이다.
		private StatContainer findHeroStats()
		{
			if (UnitManager.HasInstance == false)
			{
				return null;
			}

			IReadOnlyList<UnitBase> heroes = UnitManager.Instance.GetByType(UnitType.Hero);
			for (int i = 0; i < heroes.Count; i++)
			{
				UnitBase hero = heroes[i];
				if (hero != null && hero.IsDead == false)
				{
					return hero.Stats;
				}
			}

			return null;
		}

		private void build(StatContainer stats)
		{
			_offensive.Clear();
			_defensive.Clear();
			_utility.Clear();

			_rows.Clear();

			Dictionary<Stat, Table_Stat.Row> all = Table_Stat.All();
			Dictionary<Stat, Table_Stat.Row>.Enumerator e = all.GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_Stat.Row row = e.Current.Value;
				if (row.ID == Stat.None || row.Display == false)
				{
					continue;
				}

				_rows.Add(row);
			}

			_rows.Sort(compareStatId);	// Dictionary 는 순서를 보장하지 않는다 — 테이블 행 순서로 되돌린다

			for (int i = 0; i < _rows.Count; i++)
			{
				Table_Stat.Row row = _rows[i];

				float shown = toShown(row, (stats != null) ? stats.GetStat(row.ID) : 0f);

				StatSlotData data;
				data.iconAddress = row.Icon;
				data.name = Loc.Get(row.Name);
				data.value = buildValue(row, shown);

				// 상한이 있는 스탯을 상한 넘게 모았으면 모은 값도 괄호로 보인다
				float raw = (stats != null) ? stats.GetUncappedStat(row.ID) : 0f;
				string rawText = buildValue(row, toShown(row, raw));
				if (row.MaxValue > 0f && raw > row.MaxValue && rawText != data.value)
				{
					data.value = "<color=" + CapColor + ">" + data.value + "</color> <size=70%><color=" + OverColor + ">(" + rawText + ")</color></size>";
				}

				data.isZero = Mathf.Approximately(shown, 0f);

				switch (row.Category)
				{
					case StatCategory.Offensive:
						_offensive.Add(data);
						break;

					case StatCategory.Defensive:
						_defensive.Add(data);
						break;

					case StatCategory.Utility:
						_utility.Add(data);
						break;
				}
			}
		}

		// Percent 스탯은 0.35 처럼 비율로 저장되어 있다 — 표시할 때만 100 을 곱한다 (설계 3.5).
		private static float toShown(Table_Stat.Row row, float value)
		{
			return (row.ValueType == StatValueTypes.Percent) ? value * 100f : value;
		}

		// "2,384" · "232.89%" — 이름은 Table_Stat 의 Name 컬럼이 소유하고, 값 색은 USS 가 정한다.
		private static string buildValue(Table_Stat.Row row, float shown)
		{
			string unit = (row.ValueType == StatValueTypes.Percent) ? "%" : string.Empty;
			return shown.ToString("#,0.##") + unit;
		}

		private int compareStatId(Table_Stat.Row a, Table_Stat.Row b)
		{
			return ((int)a.ID).CompareTo((int)b.ID);
		}
	}
}
