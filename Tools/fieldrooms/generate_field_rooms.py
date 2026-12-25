# 필드 방 생성기 — 지역의 타일 · 소품 그림 한 장과 방 배치(JSON)를 만든다.
#
# 실행: python Tools/fieldrooms/generate_field_rooms.py            (Pillow 필요)
# 결과: Assets/Project/Art/Maps/Field/FieldTiles_<지역>.png + Tools/fieldrooms/FieldRooms_<지역>.json
# 이어서 유니티 메뉴 Tools/Field/방 프리펩 만들기 를 누르면 타일 에셋과 방 프리펩이 다시 만들어진다.
#
# 방 규칙 (맵시스템 설계 6.3)
#   · 방 안에는 막는 것이 없다. 바닥 무늬와 잔돌 · 풀은 밟고 지나간다. 막히는 곳은 방 테두리뿐이다.
#   · 큰 나무 · 바위는 위쪽과 옆의 위쪽 절반에만 둔다. 아래쪽은 절벽 턱과 낮은 소품이라 캐릭터를 가리지 않는다.
#
# 좌표: 꼭짓점 (r, c) — r 은 위에서 아래로 0 ~ size. JSON 의 셀 y 는 유니티처럼 아래에서 위로 센다.
import json
import math
import os
import random

from PIL import Image, ImageEnhance

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..')).replace('\\', '/')
ART = ROOT + '/ProjectOne/Assets/ThirdParty/RafaelMatos/'
OUT_ART = ROOT + '/ProjectOne/Assets/Project/Art/Maps/Field/'
OUT_JSON = ROOT + '/Tools/fieldrooms/'

T = 32			# 타일 한 칸(픽셀)
PAD = 2			# 타일 사이 번짐 방지 — 가장자리 픽셀을 이만큼 늘려 둔다
MARGIN = 10		# 방 바깥 땅을 깔 칸 수 — 카메라가 히어로를 따라가 방 밖도 보인다
GROUND = 2		# 바닥(셀 캐시 범위)이 방 틀 밖으로 나가는 칸 수 — 통로 길이와 같다
DOOR_N, DOOR_E, DOOR_S, DOOR_W = 1, 2, 4, 8


def load(path):
	return Image.open(ART + path).convert('RGBA')


# ── 타일 이음 ─────────────────────────────────────────────────
# 타일셋 왼쪽 위의 십자 모양 견본(5 × 5)에서, 네 꼭짓점이 안인지에 따라 어느 칸을 쓰는지 얻는다.

def corners(verts, r, c):
	return ((r, c) in verts, (r, c + 1) in verts, (r + 1, c) in verts, (r + 1, c + 1) in verts)


CROSS = {(r, c) for r in range(1, 5) for c in range(1, 5)} - {(1, 1), (1, 4), (4, 1), (4, 4)}
PIECES = {}
for _r in range(5):
	for _c in range(5):
		PIECES.setdefault(corners(CROSS, _r, _c), (_r, _c))
FULL = (True, True, True, True)
NONE = (False, False, False, False)
BOTTOM = (True, True, False, False)
BOTTOM_LEFT = (False, True, False, False)
BOTTOM_RIGHT = (True, False, False, False)
DIAGONALS = ((True, False, False, True), (False, True, True, False))


def piece_name(mask):
	return ''.join('1' if m else '0' for m in mask)


# 한 줄 돌기와 대각선 이음은 타일이 없다 — 없어질 때까지 다듬는다.
def clean(verts, size):
	for _ in range(20):
		kept = {(r, c) for r, c in verts if ((r, c - 1) in verts or (r, c + 1) in verts) and ((r - 1, c) in verts or (r + 1, c) in verts)}
		for r in range(-3, size + 4):
			for c in range(-3, size + 4):
				if corners(kept, r, c) in DIAGONALS:
					kept |= {(r, c), (r, c + 1), (r + 1, c), (r + 1, c + 1)}
		if kept == verts:
			break
		verts = kept
	return verts


# ── 그림 한 장으로 모으기 ─────────────────────────────────────

class Atlas:
	def __init__(self):
		self.items = []

	def tile(self, name, image):
		big = Image.new('RGBA', (T + PAD * 2, T + PAD * 2))
		for dx in (-PAD, PAD, 0):
			for dy in (-PAD, PAD, 0):
				if dx == 0 or dy == 0:
					big.paste(image, (PAD + dx, PAD + dy))
		big.paste(image, (PAD, PAD))
		self.items.append((name, big, PAD, 'tile'))

	def prop(self, name, image):
		image = image.crop(image.getbbox())
		big = Image.new('RGBA', (image.width + 2, image.height + 2))
		big.paste(image, (1, 1))
		self.items.append((name, big, 1, 'prop'))

	def save(self, path, width=512):
		order = sorted(self.items, key=lambda i: (-i[1].height, -i[1].width))
		x = y = row = 0
		spots = []
		for name, image, inset, kind in order:
			if x + image.width > width:
				x, y, row = 0, y + row, 0
			spots.append((name, image, inset, kind, x, y))
			x += image.width
			row = max(row, image.height)
		height = 1
		while height < y + row:
			height *= 2
		sheet = Image.new('RGBA', (width, height))
		rects = []
		for name, image, inset, kind, sx, sy in spots:
			sheet.paste(image, (sx, sy))
			w, h = image.width - inset * 2, image.height - inset * 2
			rects.append({'name': name, 'x': sx + inset, 'y': height - sy - inset - h, 'w': w, 'h': h, 'prop': kind == 'prop'})
		sheet.save(path)
		return sorted(rects, key=lambda q: q['name'])


# ── 초원 ──────────────────────────────────────────────────────

def ellipse(cx, cy, rx, ry, power=2.0):
	return lambda x, y: abs((x - cx) / rx) ** power + abs((y - cy) / ry) ** power <= 1


def grass_atlas():
	atlas = Atlas()
	cliff = load('ERW-Grassland 2.0/Tilesets/platform-3tiles.png')
	dirt = load('ERW-Grassland 2.0/Tilesets/dirt1 to grass - transparency.png')
	shade = load('ERW-Grassland 2.0/Tilesets/grass extra shade to transaprency.png')
	sheet = load('ERW-Grassland 2.0/Props/Static props/Atlas-Props-sheet1.png')

	def cell(image, r, c):
		return image.crop((c * T, r * T, c * T + T, r * T + T))

	for mask, (r, c) in PIECES.items():
		if mask == NONE:
			continue
		atlas.tile('Top_' + piece_name(mask), cell(cliff, r, c))
		atlas.tile('Path_' + piece_name(mask), cell(dirt, r, c))
		atlas.tile('Shade_' + piece_name(mask), cell(shade, r, c))
	for i in range(6):
		atlas.tile('TopEdge_%d' % i, cell(cliff, 9, i))
		for k in (1, 2):
			atlas.tile('Face%d_%d' % (k, i), cell(cliff, 9 + k, i))
	for k in (1, 2):
		atlas.tile('FaceLeft%d' % k, cell(cliff, 4 + k, 1))
		atlas.tile('FaceRight%d' % k, cell(cliff, 4 + k, 3))

	rng = random.Random(3)
	for i in range(6):
		ground = Image.new('RGBA', (T, T), (34, 92, 48, 255))
		for _ in range(i if i < 3 else 0):
			x, y = rng.randrange(2, 18, 2), rng.randrange(4, 26, 2)
			ground.paste((39, 103, 54, 255), (x, y, x + rng.choice((8, 12)), y + 4))
		atlas.tile('Outer_%d' % i, ground)

	boxes = {
		'Tree_0': (520, 1850, 695, 2030), 'Tree_1': (712, 1845, 832, 2030), 'Tree_2': (845, 1845, 945, 2030),
		'Bush_0': (304, 1610, 372, 1655), 'Bush_1': (395, 1610, 462, 1655), 'Bush_2': (232, 1610, 282, 1652),
		'Stump_0': (200, 2060, 242, 2100), 'Stump_1': (292, 2060, 342, 2100), 'Log_0': (190, 2140, 256, 2174), 'Log_1': (256, 2140, 320, 2174),
		'Rock_0': (862, 1155, 922, 1212), 'Rock_1': (900, 1095, 958, 1136), 'Rock_2': (1000, 1180, 1046, 1216),
		'Pebble_0': (800, 1280, 866, 1312), 'Pebble_1': (864, 1218, 892, 1246), 'Pebble_2': (896, 1218, 926, 1246), 'Pebble_3': (862, 1318, 890, 1336),
		'Flower_0': (232, 1610, 282, 1652), 'Flower_1': (296, 1930, 344, 1976),
	}
	for name, box in boxes.items():
		atlas.prop(name, sheet.crop(box))
	return atlas


GRASS = dict(
	name='Grass',
	tint=(0.34, 0.5, 0.42),		# 방 바깥 소품에 입히는 어두운 색
	atlas=grass_atlas,
	tall=['Tree_0', 'Tree_1', 'Tree_2'],
	low=['Bush_0', 'Bush_1', 'Stump_0', 'Stump_1', 'Log_0', 'Log_1', 'Rock_1', 'Rock_2'],
	top_low=['Bush_0', 'Bush_1', 'Rock_0', 'Rock_1'],
	flat=['Pebble_0', 'Pebble_1', 'Pebble_2', 'Pebble_3', 'Flower_0'],
	outer=['Bush_0', 'Bush_1'],
	edge_count=6,
	outer_count=6,
	rooms=[
		dict(id=10101, size=24, doors=DOOR_E, seed=11, shape=[ellipse(12, 12, 11.2, 10.8)], paths=[(12, 12, 4.4, 3.6), (7, 17, 2.8, 1.9)]),
		dict(id=10102, size=24, doors=DOOR_E | DOOR_W, seed=12, shape=[ellipse(8.5, 10, 7.8, 8), ellipse(15.5, 14.5, 7.8, 8)], paths=[(8, 9.5, 3.6, 3), (16, 15, 3.8, 3)]),
		dict(id=10103, size=24, doors=DOOR_E | DOOR_W, seed=13, shape=[ellipse(12, 10.5, 11.2, 8, 2.6), ellipse(12, 16.5, 8, 6.5)], paths=[(12, 12, 6.5, 2.6), (12, 18, 2.8, 2)]),
		dict(id=10104, size=24, doors=DOOR_N | DOOR_E | DOOR_W, seed=14, shape=[ellipse(12, 12, 11.2, 11.2, 4)], paths=[(12, 12, 5.4, 4.6)]),
		dict(id=10112, size=24, doors=DOOR_S, seed=15, shape=[ellipse(10.5, 9.5, 9.7, 7.8), ellipse(14, 15.5, 9, 7.7)], paths=[(11, 11.5, 5, 3.6)]),
		dict(id=10108, size=28, doors=DOOR_N | DOOR_W, seed=16, shape=[ellipse(14, 14, 13.2, 13.2, 3)], paths=[(14, 14, 7, 5.6)]),
	])


# ── 사막 ──────────────────────────────────────────────────────

# 비스듬한 타원 — 오른쪽으로 갈수록 lean 만큼 내려간다
def slant(cx, cy, rx, ry, lean, power=2.0):
	return lambda x, y: abs((x - cx) / rx) ** power + abs((y - cy - (x - cx) * lean) / ry) ** power <= 1


# 풀색만 모래색으로 바꾼다. gain 이 작을수록 짙은 모래가 된다.
def sand(image, gain=1.0):
	pixels = image.load()
	for y in range(image.height):
		for x in range(image.width):
			r, g, b, a = pixels[x, y]
			if a and g > r * 1.08 and g > b:
				k = ((g + r) / 340) ** 0.55 * gain
				pixels[x, y] = (min(255, int(222 * k)), min(255, int(192 * k)), min(255, int(132 * k)), a)
	return image


# 흙을 모래에 섞어 밟아 다져진 길로 만든다
def packed(image):
	pixels = image.load()
	for y in range(image.height):
		for x in range(image.width):
			r, g, b, a = pixels[x, y]
			pixels[x, y] = (r + (214 - r) * 6 // 10, g + (176 - g) * 6 // 10, b + (118 - b) * 6 // 10, a)
	return image


def desert_atlas():
	atlas = Atlas()
	cliff = sand(load('ERW-Grassland 2.0/Tilesets/platform-3tiles.png'))
	dirt = packed(sand(load('ERW-Grassland 2.0/Tilesets/dirt1 to grass - transparency.png')))
	shade = sand(load('ERW-Grassland 2.0/Tilesets/grass extra shade to transaprency.png'), 1.08)
	full = load('ERW-Grassland 2.0/Tilesets/full tiles sand.png')
	sheet = load('ERW-Grassland 2.0/Props/Static props/Atlas-Props-sheet1.png')

	def cell(image, r, c):
		return image.crop((c * T, r * T, c * T + T, r * T + T))

	for mask, (r, c) in PIECES.items():
		if mask == NONE:
			continue
		atlas.tile('Top_' + piece_name(mask), cell(cliff, r, c))
		atlas.tile('Path_' + piece_name(mask), cell(dirt, r, c))
		atlas.tile('Shade_' + piece_name(mask), cell(shade, r, c))
	for i in range(11):
		atlas.tile('TopFull_%d' % i, cell(full, 0, i))
	for i in range(6):
		atlas.tile('TopEdge_%d' % i, cell(cliff, 9, i))
		for k in (1, 2):
			atlas.tile('Face%d_%d' % (k, i), cell(cliff, 9 + k, i))
	for k in (1, 2):
		atlas.tile('FaceLeft%d' % k, cell(cliff, 4 + k, 1))
		atlas.tile('FaceRight%d' % k, cell(cliff, 4 + k, 3))

	rng = random.Random(3)
	for i in range(6):
		ground = Image.new('RGBA', (T, T), (126, 82, 56, 255))
		for _ in range(i if i < 3 else 0):
			x, y = rng.randrange(2, 18, 2), rng.randrange(4, 26, 2)
			ground.paste((138, 92, 62, 255), (x, y, x + rng.choice((8, 12)), y + 4))
		atlas.tile('Outer_%d' % i, ground)

	boxes = {
		'Palm_0': (5, 905, 90, 1040), 'Palm_1': (108, 893, 192, 1042), 'Palm_2': (214, 880, 342, 1030), 'Palm_3': (480, 905, 560, 1035),
		'Boulder_0': (768, 838, 856, 895), 'Boulder_1': (966, 838, 1054, 893), 'Boulder_2': (768, 902, 854, 958), 'Boulder_3': (868, 902, 928, 960), 'Boulder_4': (932, 908, 993, 956),
		'Rock_0': (898, 838, 956, 890), 'Rock_1': (995, 908, 1046, 945), 'Rock_2': (812, 993, 858, 1026), 'Rock_3': (926, 960, 961, 990),
		'Stone_0': (868, 995, 894, 1022), 'Stone_1': (895, 993, 925, 1022), 'Stone_2': (930, 995, 956, 1022), 'Stone_3': (960, 993, 988, 1022),
		'Pebble_0': (800, 1022, 862, 1058), 'Pebble_1': (864, 1032, 896, 1058), 'Pebble_2': (896, 1032, 928, 1056),
	}
	for name, box in boxes.items():
		atlas.prop(name, sheet.crop(box))
	return atlas


BOULDERS = ['Boulder_0', 'Boulder_1', 'Boulder_2', 'Boulder_3', 'Boulder_4']

DESERT = dict(
	name='Desert',
	atlas=desert_atlas,
	tint=(0.62, 0.5, 0.46),
	tall=BOULDERS,
	accent=['Palm_0', 'Palm_1', 'Palm_2', 'Palm_3'],
	low=['Rock_1', 'Rock_2', 'Rock_3', 'Stone_0', 'Stone_1', 'Stone_2', 'Stone_3'],
	top_low=['Rock_0', 'Rock_1', 'Rock_2'],
	flat=['Pebble_0', 'Pebble_1', 'Pebble_2', 'Stone_0', 'Stone_2'],
	outer=['Rock_0', 'Rock_1', 'Boulder_4'],
	edge_count=6,
	outer_count=6,
	full_count=11,
	rooms=[
		dict(id=10201, size=24, doors=DOOR_W, seed=21, shape=[slant(12, 12, 11.2, 7.6, 0.42)], paths=[(12, 12, 4, 2.8), (17, 15, 3, 2.2)]),
		dict(id=10202, size=24, doors=DOOR_E | DOOR_W, seed=22, shape=[slant(12, 12, 11.2, 7.4, -0.45)], paths=[(8, 14.5, 3.6, 2.4), (15.5, 9, 3.4, 2.4)]),
		dict(id=10203, size=24, doors=DOOR_E | DOOR_W, seed=23, shape=[slant(8.5, 9.5, 8.2, 7.4, -0.25), slant(15.5, 14.5, 8.2, 7.6, -0.25)], paths=[(12, 12, 5, 2.8)]),
		dict(id=10204, size=24, doors=DOOR_N | DOOR_E | DOOR_W, seed=24, shape=[slant(12, 12, 11.4, 9, 0.3, 3)], paths=[(12, 12, 4.6, 3.8), (17.5, 17, 2.8, 2)]),
		dict(id=10213, size=24, doors=DOOR_S, seed=25, shape=[slant(13.5, 9, 9, 7, 0.3), slant(10, 15.5, 8.6, 6.6, 0.3)], paths=[(12, 11, 4.4, 3.4)]),
		dict(id=10208, size=28, doors=DOOR_N | DOOR_E, seed=26, shape=[slant(14, 14, 13.2, 12, 0.18, 2.8)], paths=[(14, 14, 6.4, 5)]),
	])


# ── 유적 ──────────────────────────────────────────────────────

def rect(x0, y0, x1, y1):
	return lambda x, y: x0 <= x <= x1 and y0 <= y <= y1


def ruins_atlas():
	atlas = Atlas()
	cliff = load('ERW-Ancient Ruins/Tilesets/wall-1 - 3 tiles tall.png')
	stone = load('ERW-Ancient Ruins/Tilesets/stone ground-transp.png')
	light = load('ERW-Ancient Ruins/Tilesets/grass-light-transp.png')
	shade = load('ERW-Ancient Ruins/Tilesets/grass-mid tone-transp.png')
	shade.putalpha(shade.getchannel('A').point(lambda a: a * 6 // 10))
	sheet = load('ERW-Ancient Ruins/Props/Atlas-Props.png')

	def cell(image, r, c):
		return image.crop((c * T, r * T, c * T + T, r * T + T))

	for mask, (r, c) in PIECES.items():
		if mask == NONE:
			continue
		atlas.tile('Top_' + piece_name(mask), cell(cliff, r, c))
		atlas.tile('Path_' + piece_name(mask), cell(stone, r, c))
		atlas.tile('Shade_' + piece_name(mask), cell(shade, 1, 5) if mask == FULL else cell(shade, r + 1, c))
	atlas.tile('TopFull_0', cell(cliff, 2, 2))
	for i in range(1, 9):
		atlas.tile('TopFull_%d' % i, cell(light, 1 + i // 5, 5 + i % 5))
	for i in range(12):
		atlas.tile('PathFull_%d' % i, cell(stone, 4 + i // 6, 5 + i % 6))
		c = i if i < 6 else i + 1		# 뒤의 여섯은 금이 가고 이끼 낀 벽
		atlas.tile('TopEdge_%d' % i, cell(cliff, 9, c))
		for k in (1, 2):
			atlas.tile('Face%d_%d' % (k, i), cell(cliff, 9 + k, c))
	for k in (1, 2):
		atlas.tile('FaceLeft%d' % k, cell(cliff, 4 + k, 1))
		atlas.tile('FaceRight%d' % k, cell(cliff, 4 + k, 3))

	rng = random.Random(3)
	for i in range(6):
		ground = Image.new('RGBA', (T, T), (92, 84, 44, 255))
		for _ in range(i if i < 3 else 0):
			x, y = rng.randrange(2, 18, 2), rng.randrange(4, 26, 2)
			ground.paste((102, 94, 50, 255), (x, y, x + rng.choice((8, 12)), y + 4))
		atlas.tile('Outer_%d' % i, ground)

	boxes = {
		'Statue': (10, 1365, 90, 1470),
		'Pillar_0': (0, 1264, 66, 1340), 'Pillar_1': (76, 1262, 116, 1340), 'Pillar_2': (136, 1262, 180, 1336), 'Pillar_3': (204, 1264, 246, 1340),
		'Pillar_4': (875, 1055, 920, 1120), 'Pillar_5': (937, 1055, 982, 1120), 'Pillar_6': (382, 1470, 482, 1538),
		'Tree_0': (0, 288, 130, 478), 'Tree_1': (134, 288, 256, 478), 'Tree_2': (2, 680, 108, 828), 'Tree_3': (130, 700, 220, 826),
		'Block_0': (320, 1320, 415, 1372), 'Block_1': (418, 1320, 512, 1372), 'Slab': (678, 1502, 766, 1538), 'Bricks': (620, 1386, 664, 1410),
		'Stone_0': (394, 866, 440, 896), 'Stone_1': (455, 866, 498, 896), 'Bush_0': (838, 158, 892, 194), 'Bush_1': (902, 158, 956, 194),
		'Chip_0': (0, 228, 28, 248), 'Chip_1': (35, 228, 62, 248), 'Chip_2': (66, 228, 98, 250), 'Chip_3': (0, 134, 24, 152),
		'Tuft_0': (705, 100, 735, 126), 'Tuft_1': (738, 106, 768, 128), 'Tuft_2': (646, 194, 694, 222), 'Flower': (1380, 165, 1405, 188),
	}
	for name, box in boxes.items():
		atlas.prop(name, sheet.crop(box))
	return atlas


RUINS = dict(
	name='Ruins',
	atlas=ruins_atlas,
	tint=(0.5, 0.52, 0.42),
	columns=['Pillar_0', 'Pillar_1', 'Pillar_2', 'Statue', 'Pillar_3', 'Pillar_4', 'Pillar_5', 'Pillar_6'],
	side=['Pillar_1', 'Pillar_2', 'Pillar_3'],
	back=['Tree_0', 'Tree_1', 'Tree_2', 'Tree_3'],
	low=['Block_0', 'Block_1', 'Slab', 'Bricks', 'Stone_0', 'Stone_1', 'Bush_0', 'Bush_1'],
	low_side=['Bricks', 'Stone_0', 'Stone_1', 'Bush_0', 'Bush_1'],
	flat=['Chip_0', 'Chip_1', 'Chip_2', 'Chip_3', 'Tuft_0', 'Tuft_1', 'Tuft_2', 'Flower'],
	outer=['Bush_0', 'Bush_1', 'Stone_0'],
	edge_count=12,
	outer_count=6,
	path_full_count=12,
	full_count=9,
	rooms=[
		dict(id=10301, size=24, doors=DOOR_E, seed=31, shape=[rect(2, 4, 21, 20)], paths=[(11, 12, 5, 3.6, 6), (6, 17, 2, 1.6, 6)]),
		dict(id=10302, size=24, doors=DOOR_E | DOOR_W, seed=32, shape=[rect(2, 6, 22, 17), rect(5, 4, 15, 20)], paths=[(10, 12, 2.4, 5.6, 6), (18, 12, 2, 3, 6)]),
		dict(id=10303, size=24, doors=DOOR_E | DOOR_W, seed=33, shape=[rect(2, 4, 12, 17), rect(8, 7, 22, 21)], paths=[(7, 9, 2.6, 2.6, 6), (16, 15.5, 3.4, 2.6, 6)]),
		dict(id=10304, size=24, doors=DOOR_N | DOOR_E | DOOR_W, seed=34, shape=[rect(2, 4, 22, 20)], paths=[(12, 12, 5.4, 4.4, 6), (5, 7, 1.8, 1.4, 6), (19, 17, 1.8, 1.4, 6)]),
		dict(id=10313, size=24, doors=DOOR_S, seed=35, shape=[rect(4, 4, 20, 14), rect(2, 9, 22, 20)], paths=[(12, 10, 4.4, 3.6, 6)]),
		dict(id=10308, size=28, doors=DOOR_N | DOOR_W, seed=36, shape=[rect(2, 4, 26, 25)], paths=[(14, 14, 7.4, 6.4, 6)]),
	])


# ── 왕성 ──────────────────────────────────────────────────────

# 감옥 타일은 어두워서 밝혀 쓴다
def lit(path):
	return ImageEnhance.Brightness(load(path)).enhance(1.55)


# 금테를 두른 붉은 양탄자 — 네 꼭짓점이 안인지에 따라 칸의 네 귀퉁이를 채운다
def carpet(mask):
	image = Image.new('RGBA', (T, T))
	half = T // 2

	def inside(x, y):
		return mask[(2 if y >= half else 0) + (1 if x >= half else 0)]

	def near(x, y, d):
		return all(inside(x + dx, y + dy) for dx in (-d, 0, d) for dy in (-d, 0, d))

	for y in range(T):
		for x in range(T):
			if inside(x, y):
				color = (112, 31, 49, 255) if not near(x, y, 5) else (200, 142, 78, 255) if not near(x, y, 7) else (134, 39, 58, 255)
				image.putpixel((x, y), color)
	return image


def castle_atlas():
	atlas = Atlas()
	terrain = lit('ERW-Old Prison/Tilesets/Tileset-Terrain-old prison.png')
	wall = lit('ERW-Old Prison/Tilesets/wall-2- 3 tiles tall.png')
	sheet = lit('ERW-Old Prison/Props/atlas-props-old prison.png')

	def cell(image, r, c):
		return image.crop((c * T, r * T, c * T + T, r * T + T))

	for mask, (r, c) in PIECES.items():
		if mask == NONE:
			continue
		atlas.tile('Top_' + piece_name(mask), cell(terrain, r + 1, c))
		atlas.tile('Path_' + piece_name(mask), carpet(mask))
		atlas.tile('Shade_' + piece_name(mask), cell(terrain, r + 9, c + 13))
	for i, (r, c) in enumerate(((1, 17), (1, 18), (2, 17), (2, 18), (3, 17), (3, 18))):
		atlas.tile('TopFull_%d' % i, cell(terrain, r, c))
	for i in range(5):
		atlas.tile('TopEdge_%d' % i, cell(terrain, 10, i))
		for k in (1, 2):
			atlas.tile('Face%d_%d' % (k, i), cell(terrain, 10 + k, i))
	for k in (1, 2):
		atlas.tile('FaceLeft%d' % k, cell(terrain, 5 + k, 1))
		atlas.tile('FaceRight%d' % k, cell(terrain, 5 + k, 3))
	for i in range(10):
		for k in range(3):
			atlas.tile('Wall%d_%d' % (k, i), cell(wall, 9 + k, i + 1 if i < 5 else i + 3))
	atlas.tile('Roof', cell(wall, 2, 2))

	rng = random.Random(3)
	for i in range(6):
		ground = Image.new('RGBA', (T, T), (46, 25, 46, 255))
		for _ in range(i if i < 3 else 0):
			x, y = rng.randrange(2, 18, 2), rng.randrange(4, 26, 2)
			ground.paste((56, 31, 55, 255), (x, y, x + rng.choice((8, 12)), y + 4))
		atlas.tile('Outer_%d' % i, ground)

	boxes = {
		'Candle_0': (1410, 960, 1440, 1022), 'Candle_1': (1505, 960, 1536, 1022),
		'Barrel_0': (1280, 45, 1312, 96), 'Barrel_1': (1312, 48, 1344, 96), 'Barrel_2': (1472, 48, 1504, 96),
		'Rubble_0': (32, 1028, 64, 1054), 'Rubble_1': (96, 1028, 126, 1054), 'Rubble_2': (32, 1060, 64, 1086), 'Rubble_3': (160, 1062, 192, 1086),
		'Rubble_4': (40, 1120, 84, 1150), 'Rubble_5': (106, 1120, 150, 1150),
		'Skeleton': (38, 68, 88, 92), 'Bone_0': (95, 68, 128, 92), 'Bone_1': (296, 40, 314, 58), 'Bone_2': (328, 40, 346, 58), 'Bone_3': (360, 104, 380, 124),
		'Pebble_0': (236, 1036, 246, 1048), 'Pebble_1': (264, 1036, 278, 1048),
	}
	for name, box in boxes.items():
		atlas.prop(name, sheet.crop(box))
	for i, x in enumerate((1155, 1188, 1220)):
		banner = sheet.crop((x, 1055, x + 30, 1090))
		atlas.prop('Banner_%d' % i, banner.resize((banner.width * 3 // 2, banner.height * 3 // 2), Image.NEAREST))
	return atlas


CASTLE = dict(
	name='Castle',
	atlas=castle_atlas,
	tint=(0.5, 0.4, 0.5),
	columns=['Candle_0', 'Candle_1', 'Candle_0', 'Candle_1', 'Barrel_0', 'Barrel_1', 'Barrel_2'],
	side=['Candle_0', 'Candle_1'],
	banner=['Banner_0', 'Banner_1', 'Banner_2'],
	low=['Rubble_0', 'Rubble_1', 'Rubble_2', 'Rubble_3', 'Rubble_4', 'Rubble_5', 'Skeleton', 'Bone_0'],
	low_side=['Rubble_0', 'Rubble_1', 'Rubble_2', 'Rubble_3'],
	flat=['Pebble_0', 'Pebble_1', 'Bone_0', 'Bone_1', 'Bone_2', 'Bone_3'],
	outer=['Rubble_4', 'Rubble_5', 'Rubble_0'],
	edge_count=5,
	outer_count=6,
	full_count=6,
	wall_count=10,
	rooms=[
		dict(id=10401, size=24, doors=DOOR_W, seed=41, shape=[rect(1, 7, 21, 17), rect(8, 4, 19, 21)], paths=[(13.5, 12, 4.2, 1, 40), (14, 12, 3.2, 3.2, 40)]),
		dict(id=10402, size=24, doors=DOOR_E | DOOR_W, seed=42, shape=[rect(1, 7, 23, 17), rect(5, 4, 14, 21)], paths=[(9.5, 12.5, 1.2, 5.8, 40)]),
		dict(id=10403, size=24, doors=DOOR_E | DOOR_W, seed=43, shape=[rect(1, 7, 23, 17), rect(3, 4, 11, 17), rect(13, 7, 21, 21)], paths=[(7, 10, 1.2, 3.2, 40), (17, 15, 1.2, 3.2, 40)]),
		dict(id=10404, size=24, doors=DOOR_N | DOOR_E | DOOR_W, seed=44, shape=[rect(1, 7, 23, 17), rect(5, 4, 19, 21)], paths=[(12, 14, 1, 4.2, 40)]),
		dict(id=10413, size=24, doors=DOOR_S, seed=45, shape=[rect(6, 4, 18, 21), rect(2, 7, 22, 15)], paths=[(12, 10, 7.2, 1.2, 40)]),
		dict(id=10408, size=28, doors=DOOR_N | DOOR_E, seed=46, shape=[rect(2, 4, 26, 25)], paths=[(14, 14, 5.2, 5.2, 40), (14, 14, 9.2, 1, 40), (14, 14, 1, 8.2, 40)]),
	])

REGIONS = [GRASS, DESERT, RUINS, CASTLE]


# ── 방 ────────────────────────────────────────────────────────

def corridor(side, size, half, start, end):
	mid = size // 2
	if side == DOOR_N:
		return [(r, c) for r in range(-start, end + 1) for c in range(mid - half, mid + half + 1)]
	if side == DOOR_S:
		return [(size - r, c) for r in range(-start, end + 1) for c in range(mid - half, mid + half + 1)]
	if side == DOOR_W:
		return [(r, c) for c in range(-start, end + 1) for r in range(mid - half, mid + half + 1)]
	return [(r, size - c) for c in range(-start, end + 1) for r in range(mid - half, mid + half + 1)]


def inside_blob(c, r, x, y, rx, ry, power=2):
	return abs((c - x) / rx) ** power + abs((r - y) / ry) ** power <= 1


# 위쪽 뒤편의 높은 단 — 방 위 테두리에서 세 칸 위에 두면 단의 벽면 두 칸이 방 뒤쪽 벽이 된다.
# 문 통로와 높이가 바뀌는 자리는 비우고, 좁은 조각은 만들지 않는다.
def terrace(verts, size):
	top = {}
	for r, c in verts:
		top[c] = min(top.get(c, 99), r)
	made, run = set(), []
	for c in range(min(top), max(top) + 2):
		wide = 2 < top.get(c, 99) < size // 2 - 3 and all(top.get(n, 99) >= top[c] for n in range(c - 2, c + 3))
		if wide and (not run or top[run[-1]] == top[c]):
			run.append(c)
			continue
		if len(run) >= 5:
			made |= {(r, n) for n in run for r in range(top[n] - 7, top[n] - 2)}
		run = [c] if wide else []
	return made


# 위쪽 뒤편의 높은 벽 — 방 위 테두리마다 벽면 세 칸을 세우고 그 위를 지붕으로 덮는다. 북쪽 문 앞은 비운다.
def back_wall(body, room):
	mid = room['size'] // 2
	top = {}
	for r, c in body:
		top[c] = min(top.get(c, 99), r)
	made = {}
	for c in range(min(top) - 1, max(top) + 1):
		near = [top[n] for n in (c, c + 1) if top.get(n, 99) < mid - 3]		# 옆문 통로는 뒷벽이 없다
		edge = max(near, default=mid)
		if near and not (room['doors'] & DOOR_N and mid - 2 <= c < mid + 2):
			made[c] = edge
	return made


def build_room(region, room):
	size = room['size']
	rng = random.Random(room['seed'])
	sides = [s for s in (DOOR_N, DOOR_E, DOOR_S, DOOR_W) if room['doors'] & s]

	body = {(r, c) for r in range(1, size) for c in range(1, size) if any(f(c, r) for f in room['shape'])}
	for side in sides:
		body |= set(corridor(side, size, 2, -1, 5))		# 문 안쪽은 넓게 터서 걸리지 않게 한다
	body = clean(body, size)
	verts = set(body)
	for side in sides:
		verts |= set(corridor(side, size, 1, 1, 5))
	verts = clean(verts, size)
	if 'back' in region:
		verts |= terrace(verts, size)

	layers = {'outer': [], 'floor': [], 'cliff': [], 'top': [], 'path': [], 'wall': [], 'gate': []}

	def add(layer, r, c, name):
		layers[layer].append({'x': c, 'y': size - 1 - r, 't': name})

	cells = [(r, c) for r in range(-MARGIN, size + MARGIN) for c in range(-MARGIN, size + MARGIN)]
	for r, c in cells:
		inside = -GROUND <= r < size + GROUND and -GROUND <= c < size + GROUND
		add('floor' if inside else 'outer', r, c, 'Outer_%d' % rng.randrange(region['outer_count']))

	# 절벽 — 아래쪽 가장자리마다 벽면 두 칸이 내려간다
	faces = {}
	for r, c in cells:
		mask = corners(verts, r, c)
		if mask in (BOTTOM, BOTTOM_LEFT, BOTTOM_RIGHT):
			pick = rng.randrange(region['edge_count'])
			for k in (1, 2):
				faces[(r + k, c)] = 'Face%d_%d' % (k, pick) if mask == BOTTOM else ('FaceLeft%d' if mask == BOTTOM_LEFT else 'FaceRight%d') % k
			add('top', r, c, 'TopEdge_%d' % pick if mask == BOTTOM else 'Top_' + piece_name(mask))
		elif mask == FULL and 'full_count' in region:
			# 거의 민무늬를 쓰고 가끔만 무늬가 있는 칸을 섞는다
			add('top', r, c, 'TopFull_%d' % (rng.randrange(region['full_count']) if rng.random() < 0.35 else 0))
		elif mask != NONE:
			add('top', r, c, 'Top_' + piece_name(mask))
	# 계단처럼 이어진 벽면 — 옆에도 벽면이 있으면 모서리 대신 이어지는 면을 쓰고, 풀 자락은 맨 아래 칸에만 둔다
	stairs = {}
	for (r, c), name in faces.items():
		corner = -1 if 'Left' in name else 1 if 'Right' in name else 0
		low = (r + 1, c) not in faces
		if corner != 0 and (r, c + corner) not in faces:
			stairs[(r, c)] = name[:-1] + ('2' if low else '1')
		else:
			stairs[(r, c)] = 'Face%d_%d' % (2 if low else 1, rng.randrange(region['edge_count']))
	for r, c in cells:
		mask = corners(verts, r, c)
		if (mask == BOTTOM_LEFT and (r, c - 1) in faces) or (mask == BOTTOM_RIGHT and (r, c + 1) in faces):
			stairs[(r, c)] = 'Face1_%d' % rng.randrange(region['edge_count'])
	for (r, c), name in stairs.items():
		add('cliff', r, c, name)

	# 흙길 — 문마다 방 안쪽까지 이어진다
	path = {(r, c) for r in range(size + 1) for c in range(size + 1) for (x, y, rx, ry, *power) in room['paths'] if inside_blob(c, r, x, y, rx, ry, *power)}
	for side in sides:
		path |= set(corridor(side, size, 1, 1, size // 2))
	path = clean({v for v in path if v in verts}, size)
	for r, c in cells:
		mask = corners(path, r, c)
		if mask == FULL and 'path_full_count' in region:
			add('path', r, c, 'PathFull_%d' % rng.randrange(region['path_full_count']))
		elif mask != NONE:
			add('path', r, c, 'Path_' + piece_name(mask))

	# 뒤쪽 벽 — 바닥 테두리를 덮도록 양탄자와 같은 맨 위 층에 둔다
	walls = back_wall(body, room) if 'wall_count' in region else {}
	for c, edge in walls.items():
		pick = rng.randrange(region['wall_count'])
		for k in range(3):
			add('path', edge - 3 + k, c, 'Wall%d_%d' % (k, pick))
			add('path', edge - 6 + k, c, 'Roof')

	# 짙은 풀 · 모래 얼룩 — 흙길과 겹치지 않는 자리에만
	shade, tries = set(), 0
	while len(shade) < size * 4 and tries < 900:
		tries += 1
		x, y, lean = rng.uniform(3, size - 3), rng.uniform(4, size - 3), rng.choice((-1, 1))
		lumps = [(x, y, rng.uniform(2, 2.8), 1.5), (x + rng.uniform(1.2, 2.2), y + lean * rng.uniform(1.2, 1.8), 1.8, 1.6)]
		blob = {(r, c) for r in range(size + 1) for c in range(size + 1) if any(((c - u) / rx) ** 2 + ((r - v) / ry) ** 2 <= 1 for u, v, rx, ry in lumps)}
		if all((r + dr, c + dc) in body and (r + dr, c + dc) not in path and (r + dr, c + dc) not in shade for r, c in blob for dr in (-1, 0, 1) for dc in (-1, 0, 1)):
			shade |= clean(blob, size)
	for r, c in cells:
		mask = corners(shade, r, c)
		if mask != NONE:
			add('path', r, c, 'Shade_' + piece_name(mask))

	top, bottom, left, right = {}, {}, {}, {}
	for r, c in body:
		top[c] = min(top.get(c, 99), r)
		bottom[c] = max(bottom.get(c, -99), r)
		left[r] = min(left.get(r, 99), c)
		right[r] = max(right.get(r, -99), c)
	mid = size / 2
	props = []		# (이름, x, y 발밑, 막는가, 어둡게)

	# 위쪽 — 석상 · 기둥을 띄엄띄엄 세우고, 뒤편 단 위에는 나무를 심는다
	for c in range(min(top) + 1, max(top), 2) if 'columns' in region else ():
		if top[c] > mid - 3 or (room['doors'] & DOOR_N and abs(c - mid) < 4) or rng.random() < 0.4:
			continue
		name = rng.choice(region['columns'])
		if walls and not (top.get(c - 1) == top[c] == top.get(c + 1)):
			continue		# 뒷벽이 꺾이는 모서리에 세우면 옆 벽 지붕 위에 떠 보인다
		props.append((name, c, top[c] + 0.9, False, False))
	for c in range(min(top), max(top) + 1, 3) if 'back' in region else ():
		if all((top[c] - 4, n) in verts for n in (c - 1, c, c + 1)):
			props.append((rng.choice(region['back']), c, top[c] - 3.9 - rng.uniform(0, 1), False, False))
	for c in range(min(walls) + 2, max(walls), 3) if walls else ():
		if c in walls and walls.get(c - 1) == walls[c]:
			props.append((rng.choice(region['banner']), c, walls[c] - 0.75, False, False))
	upper = [r for r in left if r < mid - 2]
	for r in range(6, int(mid) - 2, 3) if 'side' in region else ():
		if r in left:
			pair = [(rng.choice(region['side']), x, r + 1, False, False) for x in (left[r] + 0.2, right[r] - 0.2)]
			# 뒷벽이 있으면 바깥 끝에만 세운다 — 안으로 들어간 줄은 옆 벽 지붕과 겹친다
			if not walls or left[r] == min(left[n] for n in upper):
				props.append(pair[0])
			if not walls or right[r] == max(right[n] for n in upper):
				props.append(pair[1])

	# 위쪽 — 큰 나무. 문이 있으면 그 앞은 낮은 것만 둔다.
	for c in range(min(top), max(top) + 1) if 'tall' in region else ():
		if top[c] > mid - 3:
			continue
		if room['doors'] & DOOR_N and abs(c - mid) < 5:
			if abs(c - mid) >= 2.5:
				props.append((rng.choice(region['top_low']), c, top[c] + 0.5, False, False))
			continue
		props.append((rng.choice(region['tall']), c + rng.uniform(-0.3, 0.3), top[c] + 1.0 + rng.uniform(0, 0.4), True, False))
	if 'accent' in region:
		for c in range(min(top) + 1, max(top), 4):
			if top[c] <= mid - 3 and not (room['doors'] & DOOR_N and abs(c - mid) < 5):
				props.append((rng.choice(region['accent']), c + rng.uniform(-0.5, 0.5), top[c] + 1.5, True, False))
	for r in range(4, int(mid) - 3, 2) if 'tall' in region else ():
		if r in left:
			props.append((rng.choice(region['tall']), left[r] + 0.4, r + 0.8, True, False))
			props.append((rng.choice(region['tall']), right[r] - 0.4, r + 0.8, True, False))

	# 아래쪽 — 낮은 것만, 걸리지 않게 턱 위에 올린다
	for r in range(int(mid) + 4, size - 2):
		if r in left and rng.random() < 0.55:
			props.append((rng.choice(region.get('low_side', region['low'])), left[r] - 0.1, r + 0.4, False, False))
		if r in right and rng.random() < 0.55:
			props.append((rng.choice(region.get('low_side', region['low'])), right[r] + 0.1, r + 0.4, False, False))
	c = min(bottom) + 3
	while c < max(bottom) - 2:
		if bottom[c] > mid + 4 and not (room['doors'] & DOOR_S and abs(c - mid) < 3.5):
			props.append((rng.choice(region['low']), c, bottom[c] + 0.45, False, False))
		c += rng.choice((2, 3, 4))

	# 막는 셀 — 방 안쪽 칸만 걷고, 큰 나무 줄기 자리는 뺀다
	walk = {(r, c) for r, c in cells if corners(body, r, c) == FULL}
	for name, x, y, solid, _ in props:
		if solid:
			walk -= {(r, c) for r, c in walk if abs(c + 0.5 - x) < 1.0 and y - 2.6 < r + 0.5 < y + 0.2}
	if 'columns' in region:
		# 기둥 사이에 끼지 않게 기둥이 서는 줄을 통째로 막는다
		walk -= {(r, c) for r, c in walk if r <= max(top[c], top[c + 1]) < mid - 3}
		walk -= {(r, c) for r, c in walk if r < mid - 2 and (c <= left[r] or c + 1 >= right[r])}
	for side in sides:
		walk |= {(r, c) for r, c in cells if corners(set(corridor(side, size, 1, -1, 5)), r, c) == FULL}
	walk = connected(walk, (int(mid), int(mid)))
	gates = set()
	for side in sides:
		gates |= {(r, c) for r, c in cells if corners(set(corridor(side, size, 1, 1, 1)), r, c) == FULL}
	for r, c in cells:
		if -GROUND <= r < size + GROUND and -GROUND <= c < size + GROUND:
			if (r, c) in gates:
				add('gate', r, c, 'Outer_0')
			elif (r, c) not in walk:
				add('wall', r, c, 'Outer_0')

	# 바닥 장식 — 밟고 지나간다
	used = []
	for _ in range(400):
		if len(used) >= size // 2:
			break
		x, y = rng.uniform(2, size - 2), rng.uniform(3, size - 2)
		near = [(int(y + dy), int(x + dx)) for dy in (-1, 0, 1) for dx in (-1, 0, 1)]
		if all(n in walk for n in near) and all(math.hypot(x - u, y - v) > 3 for u, v in used) and math.hypot(x - mid, y - mid) > 3:
			used.append((x, y))
			props.append((rng.choice(region['flat']), x, y, False, False))

	# 방 바깥 — 어두운 덤불
	solid_cells = {cell for cell in cells if corners(verts, *cell) != NONE} | set(faces)
	solid_cells |= {(edge - k, c) for c, edge in walls.items() for k in range(1, 7)}
	outside = []
	for _ in range(600):
		if len(outside) >= 26:
			break
		x, y = rng.uniform(-MARGIN + 1, size + MARGIN - 1), rng.uniform(-MARGIN + 1, size + MARGIN - 1)
		if any(abs(r + 0.5 - y) < 2.5 and abs(c + 0.5 - x) < 2.5 for r, c in solid_cells) or any(math.hypot(x - u, y - v) < 4 for u, v in outside):
			continue
		outside.append((x, y))
		props.append((rng.choice(region['outer']), x, y, False, True))

	props.sort(key=lambda p: p[2])
	return {
		'id': room['id'], 'size': size, 'doors': room['doors'],
		'layers': [{'name': k, 'cells': v} for k, v in layers.items()],
		'props': [{'t': n, 'x': round(x, 3), 'y': round(size - y, 3), 'dark': d} for n, x, y, _, d in props],
		'spawns': spawns(walk, size),
	}


def connected(cells, start):
	seen, todo = {start}, [start]
	while todo:
		r, c = todo.pop()
		for n in ((r + 1, c), (r - 1, c), (r, c + 1), (r, c - 1)):
			if n in cells and n not in seen:
				seen.add(n)
				todo.append(n)
	return seen


# 스폰 지점 5곳 — 가운데와 네 방향. 둘레 두 칸이 모두 걷는 칸인 자리까지 가운데로 당긴다.
def spawns(walk, size):
	mid = size / 2
	found = [{'x': mid, 'y': mid}]
	for dx, dy in ((-0.62, -0.5), (0.62, -0.5), (-0.62, 0.5), (0.62, 0.5)):
		for step in range(20, 4, -1):
			x, y = mid + dx * mid * step / 20, mid + dy * mid * step / 20
			if all((int(y) + b, int(x) + a) in walk for a in range(-2, 3) for b in range(-2, 3)):
				found.append({'x': round(x, 2), 'y': round(size - y, 2)})
				break
	return found


def main():
	os.makedirs(OUT_ART, exist_ok=True)
	for region in REGIONS:
		rects = region['atlas']().save(OUT_ART + 'FieldTiles_%s.png' % region['name'])
		rooms = [build_room(region, room) for room in region['rooms']]
		with open(OUT_JSON + 'FieldRooms_%s.json' % region['name'], 'w', encoding='utf-8', newline='\n') as f:
			json.dump({'name': region['name'], 'outerTint': region['tint'], 'sprites': rects, 'rooms': rooms}, f, ensure_ascii=False, separators=(',', ':'))
		for room in rooms:
			print(region['name'], room['id'], '소품', len(room['props']), '스폰', len(room['spawns']))


if __name__ == '__main__':
	main()
