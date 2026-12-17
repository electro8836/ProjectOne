using UnityEngine;
using UnityEngine.InputSystem;
using ProjectOne.Unit.Input;
using ProjectOne.CameraSystem;
using ProjectOne.Settings;
using ProjectOne.UI;

namespace ProjectOne.Unit
{
	// 플레이어 단일 히어로 입력 컨트롤러 — IHeroInputProvider로부터 이동 입력을 받는다.
	// 입력 소스(KeyboardInputProvider 등)는 같은 GameObject에 함께 부착하며,
	// 키보드 provider는 시리얼라이즈된 InputActionAsset 데이터를 사용한다.
	//
	// 공격은 여기서 처리하지 않는다 — 조준·시전 모두 HeroAutoBehavior 가 담당한다.
	[RequireComponent(typeof(Hero))]
	public class HeroController : MonoBehaviour
	{
		Hero _hero;
		UnitMover _mover;
		IHeroInputProvider _input;

		// 문까지 걸어가기(방 이동 화살표) — 조이스틱을 대신 밀어 준다. 조이스틱을 만지면 풀린다.
		const float WalkArriveDistance = 0.3f;

		bool _walking;
		Vector2 _walkPoint;
		Vector2 _walkPush;

		// point 까지 걸어간 뒤 push 방향으로 계속 민다. 끝내는 쪽(FieldDirector)이 CancelWalk 를 부른다.
		public void WalkTo(Vector2 point, Vector2 push)
		{
			_walking = true;
			_walkPoint = point;
			_walkPush = push;
		}

		public void CancelWalk()
		{
			_walking = false;
		}

		// 조이스틱을 만지면 걷기가 풀린다 — 걷기를 맡긴 쪽이 이것으로 끊겼는지 본다.
		public bool IsWalking
		{
			get { return _walking; }
		}

		void Awake()
		{
			_hero = GetComponent<Hero>();
			_mover = GetComponent<UnitMover>();
			_input = GetComponent<IHeroInputProvider>();
			if (_input == null)
			{
				Debug.LogError("[HeroController] IHeroInputProvider 컴포넌트가 없습니다.");
			}
		}

		void Update()
		{
			// 테스트용 — 1/2 키로 카메라 쉐이크 확인
			if (Keyboard.current != null)
			{
				if (Keyboard.current.digit1Key.wasPressedThisFrame == true)
				{
					CameraManager.Instance.Shake("shake_01");
				}

				if (Keyboard.current.digit2Key.wasPressedThisFrame == true)
				{
					CameraManager.Instance.Shake("shake_02");
				}
			}

			if (_hero.IsDead == true)
			{
				CancelWalk();
				_hero.SetManualMove(Vector2.zero);
				_mover.Stop();
				return;
			}

			// 스탯 주입(UnitFactory) 전에는 이동속도 조회 불가 → 대기
			if (_hero.Stats == null)
			{
				return;
			}

			if (_input == null)
			{
				_hero.SetManualMove(Vector2.zero);
				return;
			}

			Vector2 move = _input.MoveInput;

			// [테스트] 조이스틱 입력이 없으면 WASD 로 이동
			if (move.sqrMagnitude < 0.01f)
			{
				move = readTestKeyboardMove();
			}

			if (move.sqrMagnitude >= 0.01f)
			{
				CancelWalk();
			}
			else if (_walking == true)
			{
				move = getWalkMove();
			}

			// 직접 이동 — 자동전투 이동으로 채우기 전에 기록한다(이동기 자동 시전 억제 · 문 통과 판정용)
			_hero.SetManualMove(move);

			// 조이스틱을 놓은 동안은 자동전투가 이동을 맡는다 — 잡으면 바로 직접 이동으로 돌아온다.
			if (move.sqrMagnitude < 0.01f && isAutoBattle() == true)
			{
				move = HeroAutoMover.GetMove(_hero);
			}

			if (move.sqrMagnitude < 0.01f)
			{
				_mover.Stop();
				return;
			}

			_mover.Move(move, _hero.MoveSpeed);
		}

		Vector2 getWalkMove()
		{
			// 미는 방향으로는 지나쳐도 도착으로 친다 — 문 안으로 들어서면 되돌아오지 않는다.
			Vector2 center = _hero.HitCenter;
			Vector2 to = _walkPoint - center;
			Vector2 side = new Vector2(_walkPush.y, -_walkPush.x);
			if (Vector2.Dot(to, _walkPush) <= WalkArriveDistance && Mathf.Abs(Vector2.Dot(to, side)) <= WalkArriveDistance)
			{
				return _walkPush;
			}

			return HeroAutoMover.Steer(center, _walkPoint);
		}

		// 방치 모드는 손을 놓고 보는 화면이다 — 설정을 바꾸지 않고 그동안만 자동전투로 다룬다.
		static bool isAutoBattle()
		{
			if (SettingsManager.Instance.UseAutoBattle == true)
			{
				return true;
			}

			return UIManager.HasInstance == true && UIManager.Instance.IsIdleMode == true;
		}

		// [테스트] WASD 방향 — 대각선은 길이 1 로 맞춘다
		Vector2 readTestKeyboardMove()
		{
			Keyboard keyboard = Keyboard.current;
			if (keyboard == null)
			{
				return Vector2.zero;
			}

			Vector2 move = Vector2.zero;
			if (keyboard.dKey.isPressed == true)
			{
				move.x += 1f;
			}

			if (keyboard.aKey.isPressed == true)
			{
				move.x -= 1f;
			}

			if (keyboard.wKey.isPressed == true)
			{
				move.y += 1f;
			}

			if (keyboard.sKey.isPressed == true)
			{
				move.y -= 1f;
			}

			return move.normalized;
		}
	}
}
