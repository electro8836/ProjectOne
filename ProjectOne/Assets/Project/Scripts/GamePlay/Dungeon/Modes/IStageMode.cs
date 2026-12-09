using System.Threading;
using Cysharp.Threading.Tasks;

namespace ProjectOne.Dungeon
{
	// 던전 단계의 클리어 방식. DungeonType enum 하나가 곧 규칙 하나다.
	// 행 대신 진입 파라미터를 받고, 모드가 자기 테이블을 읽는다.
	public interface IStageMode
	{
		UniTask SetupAsync(DungeonContext ctx, CancellationToken ct);
		DungeonResult CheckResult();
	}
}
