# -*- coding: utf-8 -*-
"""
从整屏截图里裁出二维码本体。

原理：二维码是"纯黑模块 + 纯白背景"的高频棋盘格。
按 16x16 块统计"近黑像素密度"，二维码区域的密度远高于
文字/图标/纯色背景（白字绿底的标题几乎没有近黑像素）。

用法：
    python tools/crop_qr.py sponsor/wechat.jpg sponsor/wechat.png
    python tools/crop_qr.py sponsor/alipay.jpg  sponsor/alipay.png
"""
import sys
from PIL import Image


def find_qr_box(img, block=16, black_thr=80, density_thr=0.30, dilate=1):
    """返回二维码外接矩形 (left, top, right, bottom)"""
    g = img.convert('L')
    # 近黑掩膜
    b = g.point(lambda v: 255 if v < black_thr else 0)
    gw = max(1, b.width // block)
    gh = max(1, b.height // block)
    small = b.resize((gw, gh), Image.BOX)          # 每格 = 块内黑色占比
    px = small.load()

    # 高密度块（黑占比超过阈值）
    hits = [[1 if px[x, y] >= density_thr * 255 else 0 for x in range(gw)] for y in range(gh)]

    # 膨胀：容忍模块间的白色缝隙造成的断裂
    for _ in range(dilate):
        nh = [row[:] for row in hits]
        for y in range(gh):
            for x in range(gw):
                if hits[y][x]:
                    continue
                for dy in (-1, 0, 1):
                    for dx in (-1, 0, 1):
                        ny, nx = y + dy, x + dx
                        if 0 <= ny < gh and 0 <= nx < gw and hits[ny][nx]:
                            nh[y][x] = 1
                            break
                    else:
                        continue
                    break
        hits = nh

    # 找最大连通区域
    best = None
    seen = [[0] * gw for _ in range(gh)]
    for y in range(gh):
        for x in range(gw):
            if not hits[y][x] or seen[y][x]:
                continue
            stack = [(x, y)]
            seen[y][x] = 1
            cells = []
            while stack:
                cx, cy = stack.pop()
                cells.append((cx, cy))
                for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                    nx, ny = cx + dx, cy + dy
                    if 0 <= nx < gw and 0 <= ny < gh and hits[ny][nx] and not seen[ny][nx]:
                        seen[ny][nx] = 1
                        stack.append((nx, ny))
            if best is None or len(cells) > len(best):
                best = cells

    if not best or len(best) < 20:
        return None

    xs = [c[0] for c in best]
    ys = [c[1] for c in best]
    return (min(xs) * block, min(ys) * block,
            (max(xs) + 1) * block, (max(ys) + 1) * block)


def crop_qr(src, dst, margin_ratio=0.08):
    img = Image.open(src)
    box = find_qr_box(img)
    if box is None:
        print('  [跳过] 没检测到二维码: ' + src)
        return False

    left, top, right, bottom = box
    w, h = right - left, bottom - top
    mx = int(w * margin_ratio) + 16
    my = int(h * margin_ratio) + 16
    left = max(0, left - mx)
    top = max(0, top - my)
    right = min(img.width, right + mx)
    bottom = min(img.height, bottom + my)

    out = img.crop((left, top, right, bottom)).convert('RGB')

    # 二维码下方可能有姓名/提示文字（如"魏工( )"）：
    # 保留静区（保证能扫出来），但把二维码下边缘以下的深色文字涂白。
    # 二维码下方可能有姓名/提示文字（如"魏工( )"）：
    # 从下往上找第一行"黑色像素占比高"的行 = 二维码真正的底边，
    # 其下的深色文字全部涂白（二维码与文字之间的静区本来就是白的，涂白不影响识别）。
    gray_out = out.convert('L')
    gpx = gray_out.load()
    need = out.width * 0.40

    def dense(y):
        return sum(1 for x in range(out.width) if gpx[x, y] < 110) >= need

    qr_bottom = out.height
    for y in range(out.height - 1, 2, -1):
        # 连续 3 行都很密 = 二维码的模块行；单行可能是文字笔画
        if dense(y) and dense(y - 1) and dense(y - 2):
            qr_bottom = y + 2
            break
    if qr_bottom < out.height:
        wipe = gray_out.crop((0, qr_bottom, out.width, out.height)).point(lambda v: 255 if v < 225 else v).convert('RGB')
        out.paste(wipe, (0, qr_bottom))
        # 底部再切掉几像素，彻底去掉文字边缘的抗锯齿残影
        if out.height > qr_bottom + 8:
            out = out.crop((0, 0, out.width, out.height - 8))

    out.save(dst, 'PNG', optimize=True)
    print('  %s -> %s  %dx%d  %d 字节' % (src, dst, out.width, out.height,
                                          len(open(dst, 'rb').read())))
    return True


if __name__ == '__main__':
    if len(sys.argv) < 3:
        print('用法: python crop_qr.py <源图> <输出png>')
        sys.exit(1)
    crop_qr(sys.argv[1], sys.argv[2])
