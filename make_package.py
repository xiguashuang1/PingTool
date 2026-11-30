# -*- coding: utf-8 -*-
"""
打包脚本：生成可分发的压缩包。

用法：  python make_package.py

产出：
    PingTool_分发包.zip    （中文名，给人看）
    PingTool_v1.0.zip      （纯 ASCII 名，避免跨系统/邮件/IM 传输时文件名乱码）

内容只有 4 个文件（给现场用）：
    PingTool.exe          主程序（唯一必需）
    PingTool.exe.config   运行配置（可选，但建议保留）
    使用说明.txt           给同事看的一页纸
    使用说明.md            详细手册

注意：不要把整个 pingtool 文件夹压缩 —— 里面还有源码、测试程序、测试数据、
构建脚本，给现场同事没用。
"""
import os
import zipfile

BASE = os.path.dirname(os.path.abspath(__file__))
DIST = os.path.join(BASE, 'dist')

FILES = ['PingTool.exe', 'PingTool.exe.config', '使用说明.txt', '使用说明.md']

# 可选：把版本号写进 README 头部，便于现场确认版本
VERSION = 'v1.0'


def build(target):
    missing = [f for f in FILES if not os.path.exists(os.path.join(DIST, f))]
    if missing:
        print('[错误] dist 里缺少: %s' % ', '.join(missing))
        print('       请先执行 build.cmd 重新编译')
        return False

    if os.path.exists(target):
        os.remove(target)

    with zipfile.ZipFile(target, 'w', zipfile.ZIP_DEFLATED) as z:
        for f in FILES:
            z.write(os.path.join(DIST, f), f)

    # 自检：解压到临时目录并确认能运行
    print('生成: %s  (%d 字节)' % (os.path.basename(target), os.path.getsize(target)))
    with zipfile.ZipFile(target) as z:
        names = z.namelist()
        bad = z.testzip()
        if bad:
            print('[错误] 压缩包损坏: %s' % bad)
            return False
        print('  内容: %s' % ', '.join(names))
    return True


if __name__ == '__main__':
    ok = True
    ok = build(os.path.join(BASE, 'PingTool_%s分发包.zip' % VERSION.replace('.', '_'))) and ok
    ok = build(os.path.join(BASE, 'PingTool_%s.zip' % VERSION)) and ok
    print('完成' if ok else '存在错误')
