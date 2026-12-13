using System;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace ProjectOne.Combat
{
	// 피해 숫자 묶음 렌더러 — 떠 있는 숫자 전부를 한 메시에 모아 한 번에 그린다.
	// 숫자마다 오브젝트를 만들지 않으므로 동시에 뜨는 수를 제한하지 않는다.
	//
	// 정점은 월드 좌표로 쓴다 — 그래서 Awake 에서 자신을 월드 원점에 맞춘다.
	[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
	public sealed class DamageNumberBatch : MonoBehaviour
	{
		// 종류별 모양 — 색, 등장할 때의 배율, 떠오르는 높이(최소 ~ 최대 사이 무작위)
		[Serializable]
		private struct Style
		{
			public Color32 color;
			public float fadeInScale;
			public float riseMin;
			public float riseMax;
		}

		private struct Popup
		{
			public long value;
			public Vector3 position;
			public float remainingRise;
			public float startTime;
			public float fade;
			public int spawnFrame;
			public bool started;
			public bool fadingOut;
		}

		// 종류 하나의 숫자 목록 — 수명이 모두 같아 먼저 뜬 것이 먼저 사라진다. 뒤에 넣고 앞에서 뺀다.
		private struct PopupList
		{
			public Popup[] items;
			public int count;
		}

		// 숫자 글자 하나의 사각형 — x 는 글자 원점 기준, y 는 숫자 중심 기준
		private struct Glyph
		{
			public Vector2 corner0;
			public Vector2 corner1;
			public Vector2 corner2;
			public Vector2 corner3;
			public Vector4 uv0;
			public Vector4 uv1;
			public Vector4 uv2;
			public Vector4 uv3;
			public float lastAdvance;   // 마지막 글자일 때 차지하는 폭
		}

		// 아래 _vertexLayout 과 순서·크기가 같아야 한다
		private struct Vertex
		{
			public Vector3 position;
			public Color32 color;
			public Vector4 uv;
			public Vector2 uv2;
		}

		private const float _lifetime = 0.3f;      // 떠 있는 시간 — 끝나면 사라지기 시작한다
		private const float _fadeDuration = 0.15f; // 나타나고 사라지는 시간(각각)
		private const float _riseSpeed = 3f;       // 초당 남은 높이의 몇 배를 오르는지
		private const float _textScale = 0.6f;
		private const float _fontSize = 5f;
		private const float _characterSpacing = -4f;
		private const int _maxDigits = 10;         // int 최댓값의 자릿수
		private const int _initialQuads = 1024;

		private const MeshUpdateFlags _uploadFlags = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontResetBoneBounds;

		private static readonly VertexAttributeDescriptor[] _vertexLayout =
		{
			new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
			new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
			new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4),
			new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 2)
		};

		[SerializeField] private TMP_FontAsset _font;

		// 아래로 갈수록 위에 그려진다
		[SerializeField] private Style _monsterHit;
		[SerializeField] private Style _monsterCrit;
		[SerializeField] private Style _heroHit;

		private PopupList _monsterHits;
		private PopupList _monsterCrits;
		private PopupList _heroHits;

		private readonly Glyph[] _glyphs = new Glyph[10];
		private readonly float[] _pairAdvances = new float[100];   // [앞 글자 * 10 + 뒤 글자] — 자간·커닝 포함
		private readonly int[] _digits = new int[_maxDigits];

		private MeshRenderer _renderer;
		private Mesh _mesh;
		private Vertex[] _vertices;
		private int _quadCapacity;
		private int _quadCount;

		private void Awake()
		{
			transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

			_renderer = GetComponent<MeshRenderer>();
			_renderer.sharedMaterial = _font.material;
			_renderer.enabled = false;

			_mesh = new Mesh();
			_mesh.name = "DamageNumberBatch";
			_mesh.MarkDynamic();
			GetComponent<MeshFilter>().sharedMesh = _mesh;

			_monsterHits.items = new Popup[256];
			_monsterCrits.items = new Popup[256];
			_heroHits.items = new Popup[32];

			bakeGlyphs();
			resizeBuffers(_initialQuads);

			SceneManager.sceneLoaded += onSceneLoaded;
		}

		private void OnDestroy()
		{
			SceneManager.sceneLoaded -= onSceneLoaded;
			Destroy(_mesh);
		}

		public void SpawnMonsterHit(Vector3 position, int damage)
		{
			add(ref _monsterHits, _monsterHit, position, damage);
		}

		public void SpawnMonsterCrit(Vector3 position, int damage)
		{
			add(ref _monsterCrits, _monsterCrit, position, damage);
		}

		public void SpawnHeroHit(Vector3 position, int damage)
		{
			add(ref _heroHits, _heroHit, position, damage);
		}

		private void LateUpdate()
		{
			_quadCount = 0;
			updateList(ref _monsterHits, _monsterHit);
			updateList(ref _monsterCrits, _monsterCrit);
			updateList(ref _heroHits, _heroHit);

			bool visible = _quadCount > 0;
			if (_renderer.enabled != visible)
			{
				_renderer.enabled = visible;
			}

			if (visible == true)
			{
				_mesh.SetVertexBufferData(_vertices, 0, 0, _quadCount * 4, 0, _uploadFlags);
				_mesh.SetSubMesh(0, new SubMeshDescriptor(0, _quadCount * 6), _uploadFlags);
			}
		}

		// 이전 씬의 숫자를 남기지 않는다
		private void onSceneLoaded(Scene scene, LoadSceneMode mode)
		{
			_monsterHits.count = 0;
			_monsterCrits.count = 0;
			_heroHits.count = 0;
		}

		private void add(ref PopupList list, in Style style, Vector3 position, int damage)
		{
			if (list.count == list.items.Length)
			{
				Array.Resize(ref list.items, list.count * 2);
			}

			Popup popup = default;
			popup.value = toDisplayValue(damage);
			popup.position = position;
			popup.remainingRise = UnityEngine.Random.Range(style.riseMin, style.riseMax);
			popup.spawnFrame = Time.frameCount;
			list.items[list.count] = popup;
			list.count++;
		}

		// 표시 값 — 유효 숫자 7자리까지 보여 주고 그 아래는 반올림해 0 으로 채운다 (12345678 → 12345680)
		private static long toDisplayValue(int damage)
		{
			if (damage < 10000000)
			{
				return damage;
			}

			long unit = 10;
			while (damage / unit >= 10000000)
			{
				unit *= 10;
			}

			return (long)Math.Round((double)(float)damage / unit, MidpointRounding.AwayFromZero) * unit;
		}

		private void updateList(ref PopupList list, in Style style)
		{
			float time = Time.time;
			float deltaFade = Time.deltaTime / _fadeDuration;
			float riseFactor = Mathf.Min(1f, Time.deltaTime * _riseSpeed);
			int frame = Time.frameCount;
			int expired = 0;

			for (int i = 0; i < list.count; i++)
			{
				ref Popup popup = ref list.items[i];

				// 생성된 다음 프레임부터 움직이고, 첫 움직임은 그리지 않는다
				if (popup.spawnFrame == frame)
				{
					continue;
				}

				bool firstTick = popup.started == false;
				if (firstTick == true)
				{
					popup.started = true;
					popup.startTime = time;
				}

				if (time - popup.startTime < _lifetime)
				{
					popup.fade = Mathf.Min(1f, popup.fade + deltaFade);
				}
				else
				{
					popup.fadingOut = true;
					popup.fade -= deltaFade;
					if (popup.fade <= 0f)
					{
						expired = i + 1;
						continue;
					}
				}

				float rise = popup.remainingRise * riseFactor;
				popup.remainingRise -= rise;
				popup.position.y += rise;

				if (firstTick == false)
				{
					write(popup, style);
				}
			}

			if (expired > 0)
			{
				list.count -= expired;
				Array.Copy(list.items, expired, list.items, 0, list.count);
			}
		}

		// 숫자 하나의 정점을 쓴다
		private void write(in Popup popup, in Style style)
		{
			// 자릿수 분해 — 낮은 자리부터 나오므로 뒤에서 앞으로 읽는다
			int digitCount = 0;
			long value = popup.value;
			do
			{
				_digits[digitCount] = (int)(value % 10);
				value /= 10;
				digitCount++;
			}
			while (value > 0);

			float width = _glyphs[_digits[0]].lastAdvance;
			for (int i = digitCount - 1; i > 0; i--)
			{
				width += _pairAdvances[_digits[i] * 10 + _digits[i - 1]];
			}

			// 나타나고 사라지는 동안에는 같은 모양을 두 번 겹쳐 그린다 — 흐린 상태에서도 또렷해 보인다
			bool doubled = popup.fadingOut == true || popup.fade < 1f;
			int copies = doubled == true ? 2 : 1;
			if (_quadCount + digitCount * copies > _quadCapacity)
			{
				resizeBuffers(_quadCapacity * 2);
			}

			float scale = _textScale;
			if (popup.fadingOut == false)
			{
				scale *= Mathf.Lerp(style.fadeInScale, 1f, popup.fade);
			}

			Color32 color = style.color;
			color.a = (byte)(popup.fade * popup.fade * style.color.a + 0.5f);

			int first = _quadCount * 4;
			float x = width * -0.5f;
			for (int i = digitCount - 1; i >= 0; i--)
			{
				writeQuad(_glyphs[_digits[i]], popup.position, x, scale, color);
				if (i > 0)
				{
					x += _pairAdvances[_digits[i] * 10 + _digits[i - 1]];
				}
			}

			if (doubled == true)
			{
				Array.Copy(_vertices, first, _vertices, first + digitCount * 4, digitCount * 4);
				_quadCount += digitCount;
			}
		}

		private void writeQuad(in Glyph glyph, Vector3 center, float x, float scale, Color32 color)
		{
			int index = _quadCount * 4;
			writeVertex(ref _vertices[index], glyph.corner0, center, x, scale, color, glyph.uv0);
			writeVertex(ref _vertices[index + 1], glyph.corner1, center, x, scale, color, glyph.uv1);
			writeVertex(ref _vertices[index + 2], glyph.corner2, center, x, scale, color, glyph.uv2);
			writeVertex(ref _vertices[index + 3], glyph.corner3, center, x, scale, color, glyph.uv3);
			_quadCount++;
		}

		private static void writeVertex(ref Vertex vertex, Vector2 corner, Vector3 center, float x, float scale, Color32 color, Vector4 uv)
		{
			vertex.position.x = center.x + (x + corner.x) * scale;
			vertex.position.y = center.y + corner.y * scale;
			vertex.position.z = center.z;
			vertex.color = color;
			vertex.uv = uv;
		}

		// 버퍼 확장 — 인덱스와 uv2 는 사각형마다 같은 모양이라 여기서 한 번만 채운다.
		// 정점 65535 개를 넘을 수 있어 32비트 인덱스를 쓴다.
		private void resizeBuffers(int quadCapacity)
		{
			Array.Resize(ref _vertices, quadCapacity * 4);
			int[] indices = new int[quadCapacity * 6];

			for (int i = 0; i < quadCapacity; i++)
			{
				int v = i * 4;
				_vertices[v].uv2 = new Vector2(0f, 0f);
				_vertices[v + 1].uv2 = new Vector2(0f, 1f);
				_vertices[v + 2].uv2 = new Vector2(1f, 1f);
				_vertices[v + 3].uv2 = new Vector2(1f, 0f);

				int t = i * 6;
				indices[t] = v;
				indices[t + 1] = v + 1;
				indices[t + 2] = v + 2;
				indices[t + 3] = v + 2;
				indices[t + 4] = v + 3;
				indices[t + 5] = v;
			}

			_quadCapacity = quadCapacity;
			_mesh.Clear();
			_mesh.SetVertexBufferParams(quadCapacity * 4, _vertexLayout);
			_mesh.SetIndexBufferParams(quadCapacity * 6, IndexFormat.UInt32);
			_mesh.SetIndexBufferData(indices, 0, 0, quadCapacity * 6, _uploadFlags);
			_mesh.subMeshCount = 1;

			// 화면 밖 판정으로 잘리지 않게 크게 잡는다
			_mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
		}

		// 숫자 0~9 의 모양과 글자 간격을 TextMeshPro 로 한 번만 만들어 복사해 둔다
		private void bakeGlyphs()
		{
			GameObject bakeObject = new GameObject("DigitBake");
			bakeObject.transform.SetParent(transform, false);
			TextMeshPro text = bakeObject.AddComponent<TextMeshPro>();
			text.font = _font;
			text.fontSize = _fontSize;
			text.characterSpacing = _characterSpacing;
			text.alignment = TextAlignmentOptions.Center;
			text.textWrappingMode = TextWrappingModes.NoWrap;
			text.color = Color.white;

			for (int i = 0; i < 10; i++)
			{
				text.text = i.ToString();
				text.ForceMeshUpdate(true);

				float origin = text.textInfo.characterInfo[0].origin;
				Vector3[] corners = text.textInfo.meshInfo[0].vertices;
				Vector4[] uvs = text.textInfo.meshInfo[0].uvs0;
				Vector2 offset = new Vector2(origin, 0f);

				Glyph glyph = default;
				glyph.corner0 = (Vector2)corners[0] - offset;
				glyph.corner1 = (Vector2)corners[1] - offset;
				glyph.corner2 = (Vector2)corners[2] - offset;
				glyph.corner3 = (Vector2)corners[3] - offset;
				glyph.uv0 = uvs[0];
				glyph.uv1 = uvs[1];
				glyph.uv2 = uvs[2];
				glyph.uv3 = uvs[3];
				glyph.lastAdvance = origin * -2f;   // 가운데 정렬이라 폭의 절반만큼 왼쪽에서 시작한다
				_glyphs[i] = glyph;
			}

			// 두 글자 조합 100개를 한 줄에 늘어놓고 앞뒤 원점 차이를 잰다
			StringBuilder pairs = new StringBuilder(200);
			for (int i = 0; i < 100; i++)
			{
				pairs.Append((char)('0' + i / 10));
				pairs.Append((char)('0' + i % 10));
			}

			text.text = pairs.ToString();
			text.ForceMeshUpdate(true);
			for (int i = 0; i < 100; i++)
			{
				_pairAdvances[i] = text.textInfo.characterInfo[i * 2 + 1].origin - text.textInfo.characterInfo[i * 2].origin;
			}

			_monsterHit.color = bakeColor(text, _monsterHit.color);
			_monsterCrit.color = bakeColor(text, _monsterCrit.color);
			_heroHit.color = bakeColor(text, _heroHit.color);

			Destroy(bakeObject);
		}

		// TextMeshPro 는 정점 색을 선형 공간으로 바꿔 넣는다 — 같은 재질을 쓰므로 변환된 값을 그대로 가져온다
		private static Color32 bakeColor(TextMeshPro text, Color32 color)
		{
			text.color = color;
			text.ForceMeshUpdate(true);
			return text.textInfo.meshInfo[0].colors32[0];
		}
	}
}
