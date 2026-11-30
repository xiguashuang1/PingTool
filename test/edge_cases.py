# -*- coding: utf-8 -*-
"""
健壮性（异常路径）测试：各种畸形输入下，
工具必须"给出清晰提示 + 不崩溃 + 返回非零退出码"。
"""
import os, shutil, subprocess, sys, tempfile

TOOL = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', 'dist', 'PingTool.exe'))
TMP = os.path.abspath(os.path.join(os.path.dirname(__file__), 'edge'))
if os.path.exists(TMP): shutil.rmtree(TMP)
os.makedirs(TMP)

results = []
def check(name, ok, detail=''):
    results.append((name, ok, detail))
    print(('  [PASS] ' if ok else '  [FAIL] ') + name + (('  -> ' + detail) if detail else ''))

def run(args, timeout=60):
    try:
        p = subprocess.run([TOOL] + args, capture_output=True, timeout=timeout)
        return p.returncode, (p.stdout + p.stderr).decode('utf-8', 'replace')
    except subprocess.TimeoutExpired:
        return -1, '(超时)'

print('=' * 78)
print('健壮性测试（异常输入不得崩溃）')
print('=' * 78)

# --- 畸形文件 ---
empty = os.path.join(TMP, 'empty.xlsx')
open(empty, 'wb').close()
rc, out = run(['-i', empty])
check('空 xlsx 文件：友好报错不崩溃', rc != 0 and '崩溃' not in out and ('InvalidOperation' not in out), '退出码=%d' % rc)

garbage = os.path.join(TMP, 'garbage.xlsx')
open(garbage, 'wb').write(b'NOT-A-ZIP-FILE' * 100)
rc, out = run(['-i', garbage])
check('损坏的 xlsx（不是 zip）：友好报错', rc != 0 and 'Exception' not in out and 'Unhandled' not in out, '退出码=%d' % rc)

notxlsx = os.path.join(TMP, 'fake.xlsx')
open(notxlsx, 'wb').write('id,name\n1,hello\n'.encode('utf-8'))
rc, out = run(['-i', notxlsx])
check('扩展名是 .xlsx 但内容是 csv：按文本处理', rc in (0, 1), '退出码=%d' % rc)

missing = os.path.join(TMP, 'nope.xlsx')
rc, out = run(['-i', missing])
check('文件不存在：友好报错', rc != 0 and '找不到' in out, '退出码=%d' % rc)

emptycsv = os.path.join(TMP, 'empty.csv')
open(emptycsv, 'w').close()
rc, out = run(['-i', emptycsv])
check('空文本文件：提示无有效地址', rc != 0 and '有效地址' in out, '退出码=%d' % rc)

# --- 非法参数 ---
for name, args, expect in [
    ('未知参数', ['--bogus'], None),
    ('发包次数为 0', ['-p', '127.0.0.1', '-c', '0'], None),
    ('超时为负数', ['-p', '127.0.0.1', '-t', '-5'], None),
    ('并发为 0', ['-p', '127.0.0.1', '-j', '0'], None),
    ('缺少参数值', ['-i'], None),
    ('IP 格式非法', ['-p', 'not-an-ip'], None),
    ('网段格式非法', ['--scan', '999.999.999.999/24', '-y'], None),
    ('网段过大(/8)', ['--scan', '10.0.0.0/8', '-y'], None),
    ('ARP 跨网段(无同段地址)', ['--arp', '203.0.113.0/24', '-y'], None),
    ('导出到不存在的目录', ['-p', '127.0.0.1', '-o', 'Z:\\no_such_dir\\x.csv'], None),
]:
    rc, out = run(args)
    crashed = ('Unhandled' in out) or ('Exception' in out and 'System.' in out) or rc == -1
    check('非法输入不崩溃: ' + name, not crashed, '退出码=%d' % rc)

# --- 正常输入仍要工作 ---
rc, out = run(['-p', '127.0.0.1', '-c', '1', '-t', '500'])
check('正常输入仍然工作', rc == 0 and '127.0.0.1' in out, '退出码=%d' % rc)

rc, out = run(['--scan', '127.0.0.0/30', '--quiet'])
check('扫描 /30 正常', rc == 0, '退出码=%d' % rc)

rc, out = run(['--help'])
check('--help 正常输出', rc == 0 and '--scan' in out and '--arp' in out and '--nic' in out and '--trace' in out)

rc, out = run(['--nic'])
check('--nic 正常输出', rc == 0 and 'MAC' in out)

# --- 大输入 ---
big = os.path.join(TMP, 'big.txt')
with open(big, 'w') as f:
    for i in range(5000):
        f.write('10.%d.%d.%d\n' % (i // 65536 % 256, i // 256 % 256, i % 256))
rc, out = run(['-i', big, '-c', '1', '-t', '200', '-j', '300', '--quiet'], timeout=180)
check('5000 个地址的大输入不崩溃', rc == 0, '退出码=%d' % rc)

print('\n' + '=' * 78)
passed = sum(1 for _, ok, _ in results if ok)
failed = [r for r in results if not r[1]]
print('健壮性测试: %d 项通过, %d 项失败' % (passed, len(failed)))
for name, ok, detail in failed:
    print('  [X] ' + name + ('  -> ' + detail if detail else ''))
print('=' * 78)
sys.exit(1 if failed else 0)
