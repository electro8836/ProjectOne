using UnityEngine;
using ProjectOne.Pets;
using ProjectOne.SkillBooks;
using ProjectOne.Upgrade;

namespace ProjectOne.Network
{
	// 앱 일시정지/종료 시 미저장 장착·스킬 슬롯·재능·외형·퀘스트 카운터 변경(dirty)과 모아 둔 강화 묶음을 서버에 flush 하는 전역 컴포넌트.
	// 게임 부트에서 Ensure() 로 1회 생성되어 DontDestroyOnLoad 로 유지된다.
	// (화면 닫기 flush 가 1차 경로이고, 이건 변경 후 화면을 안 닫고 앱을 백그라운드/종료할 때의 안전망.)
	public sealed class LoadoutSyncFlusher : MonoBehaviour
	{
		private static LoadoutSyncFlusher _instance;

		// 부트에서 1회 생성 — 중복 생성 방지.
		public static void Ensure()
		{
			if (_instance != null)
			{
				return;
			}

			GameObject go = new GameObject(nameof(LoadoutSyncFlusher));
			_instance = go.AddComponent<LoadoutSyncFlusher>();
			DontDestroyOnLoad(go);
		}

		// 백그라운드 전환(pause=true) — 모바일에서 앱이 종료될 수 있는 시점이라 여기서 보낸다.
		private void OnApplicationPause(bool pause)
		{
			if (pause == true)
			{
				FlushAll();
			}
		}

		private void OnApplicationQuit()
		{
			FlushAll();
		}

		// 타이틀로 돌아가기 직전(언어 변경)에도 부른다.
		public static void FlushAll()
		{
			NetworkManager.Instance.FlushLoadoutIfDirty();
			NetworkManager.Instance.FlushStashIfDirty();
			NetworkManager.Instance.FlushLockIfDirty();
			NetworkManager.Instance.FlushSkillSlotsIfDirty();
			NetworkManager.Instance.FlushTalentIfDirty();
			NetworkManager.Instance.FlushAppearanceIfDirty();
			NetworkManager.Instance.FlushQuestProgressIfDirty();
			EnhanceBatcher.Instance.Flush();
			PetEnhanceBatcher.Instance.Flush();
			SkillLevelUpBatcher.Instance.Flush();
		}
	}
}
