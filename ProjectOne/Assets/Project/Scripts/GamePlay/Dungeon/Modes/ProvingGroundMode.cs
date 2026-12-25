using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using ProjectOne.Shared;
using ProjectOne.Unit;

namespace ProjectOne.Dungeon
{
	// 증명의 전장 — 위쪽 등장 구역에서 10웨이브가 쏟아져 내려온다 (도전콘텐츠 설계 4.1).
	// 다음 웨이브는 지난 웨이브의 30% 이하만 남거나 8초가 지나면 나온다. 살아 있는 수가 상한을 넘게 될 웨이브는 자리가 날 때까지 기다린다.
	public sealed class ProvingGroundMode : ChallengeModeBase
	{
		// 한 프레임에 내보내는 수 — 한꺼번에 만들어 화면이 멈칫하지 않게 나눈다.
		private const int SpawnPerFrame = 4;

		private readonly List<int> _wave = new List<int>();
		private readonly List<Monster> _waveAlive = new List<Monster>();	// 지금 웨이브에서 살아 있는 몬스터
		private int _wavePending;		// 지금 웨이브에서 아직 만들어지는 중인 수

		public int Wave { get; private set; }

		public int WaveCount
		{
			get { return (_challenge != null) ? _challenge.WaveCount : 0; }
		}

		protected override async UniTask SpawnAsync(CancellationToken ct)
		{
			for (int wave = 1; wave <= _challenge.WaveCount; wave++)
			{
				_wave.Clear();
				ChallengeRules.AddWaveMonsters(_challenge, _stage, wave, _wave);

				while (MonsterSpawnManager.Instance.ActiveCount + _wave.Count > _challenge.MaxAlive)
				{
					await UniTask.Yield(PlayerLoopTiming.Update, ct);
				}

				Wave = wave;
				_waveAlive.Clear();
				_wavePending = _wave.Count;
				for (int i = 0; i < _wave.Count; i++)
				{
					spawnAsync(_wave[i], wave).Forget();
					if (i % SpawnPerFrame == SpawnPerFrame - 1)
					{
						await UniTask.Yield(PlayerLoopTiming.Update, ct);
					}
				}

				float elapsed = 0f;
				int remainLimit = Mathf.FloorToInt(_wave.Count * _challenge.NextWaveRemainRatio);
				while (wave < _challenge.WaveCount && elapsed < _challenge.NextWaveSeconds && countWaveRemain() > remainLimit)
				{
					await UniTask.Yield(PlayerLoopTiming.Update, ct);
					elapsed += Time.deltaTime;
				}
			}
		}

		// 등장 구역은 히어로에게 벽이다 — 몬스터에게만 지나갈 수 있게 연다.
		private async UniTaskVoid spawnAsync(int monsterId, int wave)
		{
			Monster monster = await MonsterSpawnManager.Instance.SpawnOneShotAsync(monsterId, _stage.MonsterLevel, RandomInSlotRect());
			if (monster != null)
			{
				monster.Mover.SetPassGate(true);
			}

			// 만들어지는 사이 다음 웨이브로 넘어갔으면 세지 않는다.
			if (wave != Wave)
			{
				return;
			}

			_wavePending--;
			if (monster != null)
			{
				_waveAlive.Add(monster);
			}
		}

		// 지금 웨이브의 남은 적 — 앞 웨이브에서 남은 적은 세지 않는다.
		private int countWaveRemain()
		{
			for (int i = _waveAlive.Count - 1; i >= 0; i--)
			{
				if (_waveAlive[i] == null || _waveAlive[i].IsDead == true)
				{
					_waveAlive.RemoveAt(i);
				}
			}

			return _waveAlive.Count + _wavePending;
		}
	}
}
