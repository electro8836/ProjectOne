# 모험 탭 월드 지도 그림 생성기 (월드진행 설계 8.2)
# 방 · 보스 자리는 Shared/XLS/Map.xlsx 의 MapX·MapY·BossX·BossY 를 읽는다 — 자리를 옮기면 다시 돌려 길을 맞춘다.
# 결과: Art/UI/Atlas/Textures/WorldMap/WorldMap_<월드>.png (월드마다 땅 · 길 · 소품) + WorldMapCover_<지역>.png (잠긴 지역의 어둠 · 구름, 월드 공용)
# 지도 좌표 1080x1976, 그림은 절반 크기(도트 1칸 = 화면 2칸). 월드 그림은 긴 화면을 채우도록 지도 위로 바다 320 이 더 붙는다(540x1148).
# 정식 그림이 나오면 같은 이름 · 같은 크기로 덮어쓰면 된다.
import math, os, random
import openpyxl
from PIL import Image, ImageDraw

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..')).replace('\\', '/') + '/'
ART = ROOT + 'ProjectOne/Assets/ThirdParty/RafaelMatos/'
OUT = ROOT + 'ProjectOne/Assets/Project/Art/UI/Atlas/Textures/WorldMap/'
W, H = 1080, 1976
TOP = 320		# 지도 위로 더 붙는 바다 — WorldScreen.uss 의 .world-map__image 와 같다
BOUNDS = [1458, 1183, 848]		# 지역 1|2, 2|3, 3|4 경계(지도 y)
COVER = {2: (1100, 1560), 3: (770, 1290), 4: (0, 950)}	# 지역 덮개 그림의 y 범위 — WorldScreen.uss 의 .world-map__cover--N 과 같다

A1 = Image.open(ART + 'ERW-Grassland 2.0/Props/Static props/Atlas-Props-sheet1.png').convert('RGBA')
A2 = Image.open(ART + 'ERW-Ancient Ruins/Props/Atlas-Props.png').convert('RGBA')
A3 = Image.open(ART + 'ERW-Highlands/tilesets and props/props.png').convert('RGBA')


def cut(atlas, *box):
	image = atlas.crop(box)
	return image.crop(image.getbbox())


TREE = [cut(A1, 520, 1855, 695, 2030), cut(A1, 712, 1845, 832, 2030), cut(A1, 970, 1855, 1145, 2030), cut(A1, 1160, 1845, 1278, 2030)]
BUSH = [cut(A1, 304, 1610, 372, 1655), cut(A1, 232, 1610, 280, 1650), cut(A1, 494, 1610, 566, 1655), cut(A1, 300, 1860, 344, 1912)]
PALM = [cut(A1, 5, 905, 90, 1023), cut(A1, 108, 893, 192, 1023), cut(A1, 214, 882, 332, 1023), cut(A1, 578, 872, 670, 1023)]
ROCK = [cut(A1, 1056, 835, 1148, 895), cut(A1, 1185, 838, 1245, 895), cut(A1, 1056, 900, 1145, 962), cut(A1, 1155, 900, 1215, 962)]
RUIN = [cut(A2, 872, 1052, 920, 1118), cut(A2, 936, 1052, 984, 1118), cut(A2, 1000, 1052, 1045, 1118), cut(A2, 0, 1170, 66, 1248), cut(A2, 130, 1172, 176, 1248), cut(A2, 768, 1155, 830, 1215), cut(A2, 384, 1470, 482, 1540), cut(A2, 765, 1535, 802, 1600), cut(A2, 812, 1515, 850, 1600)]
SHRUB = [cut(A2, 780, 300, 820, 382), cut(A2, 830, 318, 865, 382), cut(A2, 1100, 850, 1150, 985)]
AUTUMN = [cut(A2, 710, 682, 812, 828), cut(A2, 835, 704, 922, 828), cut(A2, 930, 690, 1042, 828)]
DEAD = [cut(A1, 1060, 1595, 1215, 1760), cut(A1, 1220, 1595, 1310, 1760), cut(A2, 1070, 690, 1150, 828)]
CLOUD = [cut(A3, 350, 1185, 512, 1250), cut(A3, 512, 1190, 675, 1245), cut(A3, 360, 1250, 500, 1312), cut(A3, 515, 1250, 665, 1305), cut(A3, 384, 1318, 578, 1372)]

# 월드마다 지역 4개의 (땅색, 길색, 소품 묶음, 소품 크기, 물들일 색) + 바다색
GRASS, SAND, STONE, CASTLE = (92, 176, 74), (224, 184, 112), (126, 150, 112), (118, 104, 132)
THEMES = {
	1: ((40, 96, 142), [(GRASS, (206, 164, 104), TREE * 2 + BUSH, .62, None), (SAND, (250, 224, 164), PALM + ROCK * 2, .72, None), (STONE, (190, 186, 160), RUIN * 2 + SHRUB, .8, None), (CASTLE, (176, 160, 184), AUTUMN + DEAD + RUIN[3:5], .62, None)]),
	2: ((34, 122, 160), [((236, 212, 150), (255, 238, 194), PALM * 2 + ROCK, .72, None), ((110, 186, 120), (222, 196, 140), PALM + BUSH * 2, .74, None), ((96, 164, 158), (206, 214, 190), RUIN + ROCK, .78, None), ((92, 122, 150), (186, 198, 208), RUIN + DEAD, .7, (90, 130, 170))]),
	3: ((26, 20, 40), [((104, 96, 112), (160, 146, 150), ROCK * 2 + DEAD, .7, (110, 96, 130)), ((86, 116, 104), (146, 164, 140), SHRUB + ROCK + DEAD, .78, (80, 140, 120)), ((126, 84, 76), (196, 144, 112), ROCK * 2 + RUIN, .76, (170, 80, 60)), ((88, 70, 112), (156, 134, 184), RUIN + DEAD, .74, (110, 70, 160))]),
	4: ((58, 110, 156), [((206, 222, 232), (168, 178, 196), TREE + BUSH, .62, (220, 236, 246)), ((178, 204, 224), (232, 240, 248), ROCK * 2 + DEAD, .7, (190, 216, 240)), ((150, 184, 214), (220, 232, 244), ROCK + RUIN, .78, (150, 196, 236)), ((134, 148, 186), (206, 212, 236), RUIN + DEAD, .7, (150, 160, 210))]),
	5: ((122, 176, 226), [((158, 208, 168), (238, 230, 200), TREE + BUSH * 2, .62, (210, 240, 230)), ((226, 206, 226), (250, 240, 236), AUTUMN + BUSH, .66, (236, 200, 230)), ((214, 210, 190), (250, 246, 226), RUIN * 2 + SHRUB, .8, (240, 232, 200)), ((178, 168, 222), (238, 228, 250), RUIN * 2, .84, (200, 184, 250))]),
}


def noise(width, height, cell, seed):
	rng = random.Random(seed)
	grid = Image.new('L', (width // cell + 3, height // cell + 3))
	grid.putdata([rng.randrange(256) for _ in range(grid.width * grid.height)])
	return grid.resize((grid.width * cell, grid.height * cell), Image.BICUBIC).crop((0, 0, width, height)).load()


Q = 4
GW, GH = W // Q, H // Q
N1, N2, N3 = noise(GW, GH, 18, 1), noise(GW, GH, 7, 2), noise(GW, GH, 30, 3)


def shade(color, k):
	return tuple(max(0, min(255, int(v * k))) for v in color)


# (지역 0~3, 해안까지 거리). 거리가 음수면 바다
def region_at(ix, iy):
	a, b, c = N1[ix, iy], N2[ix, iy], N3[ix, iy]
	x, y = ix * Q, iy * Q
	edge = min(x - 34, 1046 - x) + (c - 128) * .45 + (b - 128) * .12
	edge = min(edge, y - 110 + (a - 128) * .4)
	line = y + (a - 128) * .5 + (b - 128) * .12
	region = 3
	for r in range(3):
		if line >= BOUNDS[r]:
			region = r
			break
	return region, edge


def deep_sea(sea, mix):
	return shade(sea, 1 if mix < 95 else 1.13 if mix > 165 else 1.06)

def with_top(image, sea):
	top = Image.new('RGB', (GW, TOP // Q))
	for iy in range(top.height):
		for ix in range(GW):
			top.putpixel((ix, top.height - 1 - iy), deep_sea(sea, (N1[ix, iy] + N3[ix, iy]) / 2))
	result = Image.new('RGB', (W, H + TOP))
	result.paste(top.resize((W, TOP), Image.NEAREST), (0, 0))
	result.paste(image, (0, TOP))
	return result

def ground(sea, regions):
	image = Image.new('RGB', (GW, GH))
	pixels = image.load()
	for iy in range(GH):
		for ix in range(GW):
			region, edge = region_at(ix, iy)
			a, b, c = N1[ix, iy], N2[ix, iy], N3[ix, iy]
			if edge < 0:
				mix = (a + c) / 2
				color = shade(sea, 1.7) if edge > -9 else shade(sea, 1.35) if edge > -24 else deep_sea(sea, mix)
			else:
				mix = (a + b) / 2
				color = shade(regions[region][0], .93 if mix < 95 else 1.08 if mix > 165 else 1)
				if (ix * 7 + iy * 13 + int(b)) % 23 == 0:
					color = shade(color, .93)
				if edge < 12:
					color = shade(color, .72)
			pixels[ix, iy] = color
	return image.resize((W, H), Image.NEAREST)


def spline(points, step=26):
	result = []
	q = [points[0]] + points + [points[-1]]
	for i in range(1, len(q) - 2):
		a, b, c, d = q[i - 1:i + 3]
		for k in range(step):
			t = k / step
			result.append(tuple(.5 * ((2 * b[j]) + (-a[j] + c[j]) * t + (2 * a[j] - 5 * b[j] + 4 * c[j] - d[j]) * t * t + (-a[j] + 3 * b[j] - 3 * c[j] + d[j]) * t ** 3) for j in (0, 1)))
	return result + [points[-1]]


def road(draw, points, width, color):
	line = spline(points)
	for x, y in line:
		draw.ellipse((x - width / 2 - 4, y - width / 2 - 2, x + width / 2 + 4, y + width / 2 + 5), fill=shade(color, .66))
	for x, y in line:
		draw.ellipse((x - width / 2, y - width / 2, x + width / 2, y + width / 2), fill=color)


def resized(image, k):
	return image.resize((max(1, int(image.width * k)), max(1, int(image.height * k))), Image.LANCZOS if k < 1 else Image.NEAREST)


def tinted(image, color, amount):
	alpha = image.getchannel('A')
	mixed = Image.blend(image.convert('RGB'), Image.new('RGB', image.size, color), amount)
	mixed.putalpha(alpha)
	return mixed


def scatter(props, box, count, avoid, seed, k, tint):
	rng = random.Random(seed)
	placed = []
	tries = 0
	while len(placed) < count and tries < 4000:
		tries += 1
		x, y = rng.uniform(box[0], box[2]), rng.uniform(box[1], box[3])
		image = rng.choice(props)
		image = resized(image, k * rng.uniform(.85, 1.1) * (1.25 if image.height < 70 else 1))
		if any(abs(x - ax) < ar + image.width * .42 and ay - ar * .9 < y < ay + ar + image.height * .85 for ax, ay, ar in avoid):
			continue
		if any(math.hypot(x - px, (y - py) * 1.5) < (image.width + other.width) * .33 for py, other, px in placed):
			continue
		placed.append((y, tinted(image, tint, .34) if tint else image, x))
	return placed


# 표에서 월드별 지역 방 자리 [시작, 2, 3, 4, 정예, 보스]
def load_table():
	book = openpyxl.load_workbook(ROOT + 'Shared/XLS/Map.xlsx', data_only=True)

	def rows(name):
		values = [r for r in book[name].iter_rows(values_only=True)]
		head = [str(h).lstrip('!') if h else '' for h in values[1]]
		return [dict(zip(head, r)) for r in values[3:] if r[1] is not None]

	order = {'Start': 0, 'Normal': 1, 'Side': 4, 'Final': 5}
	fields = {f['ID']: (f['WorldID'], f['Order'] - 1, (f['SignX'], f['SignY'])) for f in rows('#Field')}
	worlds = {w['ID']: dict(boss=(w['BossX'], w['BossY']), rooms=[[] for _ in range(4)], signs=[None] * 4) for w in rows('#World')}
	for world, index, sign in fields.values():
		worlds[world]['signs'][index] = sign
	for r in sorted(rows('#FieldRoom'), key=lambda v: (order[v['RoomType']], v['ID'])):
		world, index, _ = fields[r['FieldID']]
		worlds[world]['rooms'][index].append((r['MapX'], r['MapY']))
	return worlds


def build_world(world, data):
	sea, regions = THEMES[world]
	rooms, king = data['rooms'], (data['boss'][0], data['boss'][1] + 35)
	image = ground(sea, regions)
	draw = ImageDraw.Draw(image, 'RGBA')
	avoid = [(x, y, 64) for region in rooms for x, y in region] + [(king[0], king[1] - 15, 150)] + [(x, y, 110) for x, y in data['signs']]
	for r in range(3, -1, -1):
		p = rooms[r]
		main = [p[0], p[1], p[2], p[3], p[5]]
		target = rooms[r + 1][0] if r < 3 else king
		color = regions[r][1]
		road(draw, [p[3], ((p[3][0] + p[4][0]) / 2 + 14, (p[3][1] + p[4][1]) / 2), p[4]], 16, color)
		bend = ((p[5][0] + target[0]) / 2 + (50 if r % 2 == 0 else -50), (p[5][1] + target[1]) / 2)
		road(draw, main + [bend, target], 24, color)
		avoid += [(x, y, 24) for x, y in spline(main + [bend, target], 6)]

	props = []
	boxes = [(90, 1476, 990, 1740), (90, 1200, 990, 1445), (90, 975, 990, 1170), (90, 190, 990, 830)]
	for r in range(4):
		_, _, kinds, k, tint = regions[r]
		props += scatter(kinds, boxes[r], 17 if r < 3 else 30, avoid, world * 10 + [11, 5, 9, 4][r], k, tint)
	for y, prop, x in sorted(props, key=lambda v: v[0]):
		half = prop.width * .42
		draw.ellipse((x - half, y - 8, x + half, y + 10), fill=(10, 14, 20, 70))
		image.paste(prop, (int(x - prop.width / 2), int(y - prop.height)), prop)
	with_top(image, sea).resize((W // 2, (H + TOP) // 2), Image.BOX).save(OUT + 'WorldMap_%d.png' % world)


# 잠긴 지역 덮개 — 땅 위에만 어둠을 깔고 구름을 얹는다
def build_cover(order):
	top, bottom = COVER[order]
	mask = Image.new('RGBA', (GW, GH), (0, 0, 0, 0))
	pixels = mask.load()
	for iy in range(GH):
		for ix in range(GW):
			region, edge = region_at(ix, iy)
			if region == order - 1 and edge >= 0:
				pixels[ix, iy] = (20, 15, 34, 168)
	image = mask.resize((W, H), Image.NEAREST)
	rng = random.Random(order * 7)
	low = 160 if order == 4 else BOUNDS[order - 1] + 40
	high = BOUNDS[order - 2] - 20
	for _ in range({2: 8, 3: 9, 4: 17}[order]):
		cloud = resized(rng.choice(CLOUD), rng.uniform(1.2, 2.0))
		cloud = tinted(cloud, (150, 146, 196), .38)
		cloud.putalpha(cloud.getchannel('A').point(lambda v: int(v * .86)))
		x, y = int(rng.uniform(40, 1040) - cloud.width / 2), int(rng.uniform(low, high) - cloud.height / 2)
		image.alpha_composite(cloud, (max(0, x), max(top, y)), (max(0, -x), 0))
	image.crop((0, top, W, bottom)).resize((W // 2, (bottom - top) // 2), Image.BOX).save(OUT + 'WorldMapCover_%d.png' % order)


if __name__ == '__main__':
	os.makedirs(OUT, exist_ok=True)
	for world, data in load_table().items():
		build_world(world, data)
	for order in COVER:
		build_cover(order)
