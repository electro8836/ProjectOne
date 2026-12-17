// PostToolUse 훅 — git commit 이 실행되면 노션 포트폴리오 기록을 갱신하라는 지시를 Claude 에게 넣는다.
// 기록 규칙은 CLAUDE.md "포트폴리오 기록" 절에 있다.
let raw = '';
process.stdin.setEncoding('utf8');
process.stdin.on('data', function (chunk) { raw += chunk; });
process.stdin.on('end', function () {
	let input;
	try {
		input = JSON.parse(raw);
	} catch (e) {
		return;
	}

	const command = (input.tool_input && input.tool_input.command) || '';
	// git 바로 뒤의 하위 명령이 commit 일 때만 — 전역 옵션(-C 경로, -c 키=값, --no-pager 등)은 건너뛴다
	if (!/(^|[\s;&|(])git(\s+-[^\s]+(\s+[^\s-][^\s]*)?)*\s+commit(\s|$)/.test(command) || /--dry-run/.test(command)) {
		return;
	}

	const message = '[포트폴리오 기록] 방금 git commit 이 실행됐다. 커밋이 성공했다면 푸시까지 끝낸 뒤 '
		+ 'CLAUDE.md "포트폴리오 기록" 절을 따라 노션 "시스템 목록"(page 439d7532e64681a28c1ae506335c19a5)의 '
		+ '하위 페이지를 갱신하거나 새로 만든다. 새 시스템·개편·리팩터링만 기록하고, 버그 수정·수치 조정·문서·에셋 변경이면 건너뛰고 그 사실을 한 줄로 알린다.';

	process.stdout.write(JSON.stringify({
		hookSpecificOutput: {
			hookEventName: 'PostToolUse',
			additionalContext: message
		}
	}));
});
