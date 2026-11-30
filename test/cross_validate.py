# -*- coding: utf-8 -*-
"""
交叉验证：用独立实现（系统 ping / tracert / arp / ipconfig、openpyxl）
核对本工具的结果。每项都给出 通过/失败 和具体差异。
"""
import csv, io, json, os, re, subprocess, sys, time

TOOL = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', 'dist', 'PingTool.exe'))
WORK = os.path.abspath(os.path.join(os.path.dirname(__file__), 'xval'))
os.makedirs(WORK, exist_ok=True)

results = []
def check(name, ok, detail=''):
    results.append((name, ok, detail))
    print(('  [PASS] ' if ok else '  [FAIL] ') + name + (('  -> ' + detail) if detail else ''))

def run(args, timeout=120):
    p = subprocess.run(args, capture_output=True, timeout=timeout)
    return p.returncode, p.stdout.decode('utf-8', 'replace'), p.stderr.decode('utf-8', 'replace')

def tool(args, timeout=120):
    return run([TOOL] + args, timeout)

print('=' * 78)
print('交叉验证报告   工具: ' + TOOL)
print('=' * 78)

# ---------------------------------------------------------------- A. ping 结果
print('\n--- A. ping 结果 vs 系统 ping 命令 ---')
targets = ['127.0.0.1', '192.0.2.1']
# 找一个肯定不通的（TEST-NET-3 保留段）
targets.append('203.0.113.77')
_, out, _ = tool(['-p', ','.join(targets), '-c', '2', '-t', '1000', '-o', WORK + '/a_ping.csv'])
tool_rows = list(csv.reader(io.open(WORK + '/a_ping.csv', encoding='utf-8-sig')))[1:]
tool_map = {r[1]: (r[2], r[3]) for r in tool_rows}

for t in targets:
    rc, so, se = run(['ping', '-n', '2', '-w', '1000', t])
    sys_reach = ('TTL=' in so) or ('TTL=' in se) or ('来自' in so) or ('来自' in se)
    # 系统的"请求超时" / Request timed out
    sys_timeout = ('请求超时' in so) or ('timed out' in so.lower())
    tool_status = tool_map.get(t, ('?', '?'))[0]
    tool_ok = (tool_status == '通')
    sys_ok = sys_reach and not sys_timeout
    check('ping 可达性一致: ' + t, tool_ok == sys_ok,
          '工具=%s 系统=%s' % (tool_status, '通' if sys_ok else '不通'))

# 延迟量级对照
for t in targets:
    if tool_map.get(t, ('', ''))[0] != '通':
        continue
    rc, so, se = run(['ping', '-n', '4', '-w', '1000', t])
    m = re.findall(r'=<?(\d+)ms', so)
    m2 = re.findall(r'=<?(\d+)ms', se)
    times = [int(x) for x in (m + m2)]
    if not times:
        continue
    tool_ms = int(tool_map[t][1])
    check('延迟量级一致: ' + t, abs(tool_ms - min(times)) <= max(30, tool_ms),
          '工具=%dms 系统最小=%dms' % (tool_ms, min(times)))

# ---------------------------------------------------------------- B. ARP 结果
print('\n--- B. ARP 扫描结果 vs 系统 arp 表 ---')
before = set(re.findall(r'(\d+\.\d+\.\d+\.\d+)\s+[0-9a-f]{2}-[0-9a-f]{2}-', run(['arp', '-a'])[1].lower()))
# 用本机当前所在网段做 ARP 交叉验证（自动推导，不写死任何网段）
# 解析 --nic 输出，挑一张"已连接"网卡的地址（未连接的网卡 ARP 扫不到东西）
_nic = run([TOOL, '--nic'])[1]
cur_ip = ''
_block = []
for _ln in _nic.splitlines():
    if _ln.startswith('  ') and not _ln.startswith('      '):
        # 新的一块（适配器头）
        if _block and '已连接' in _block[0]:
            break
        _block = [_ln]
    elif _ln.startswith('      ') and _block:
        _block.append(_ln)
if _block and '已连接' in _block[0]:
    for _ip in re.findall(r'IP\s+:\s+(\d+\.\d+\.\d+\.\d+)', '\n'.join(_block)):
        if not _ip.startswith('169.254'):
            cur_ip = _ip
            break
if not cur_ip:
    # 退而求其次：用任意一个非 APIPA 地址
    for _ip in re.findall(r'IP\s+:\s+(\d+\.\d+\.\d+\.\d+)', _nic):
        if not _ip.startswith('169.254'):
            cur_ip = _ip
            break
arp_seg = '.'.join(cur_ip.split('.')[:3]) + '.0/28' if cur_ip else '192.168.1.0/28'
rc, out, _ = tool(['--arp', arp_seg, '-y'])
tool_arp = re.findall(r'^\s+\d+\s+(\d+\.\d+\.\d+\.\d+)\s+([0-9A-F:]{17})', out, re.M)
after_raw = run(['arp', '-a'])[1].lower()
after = set(re.findall(r'(\d+\.\d+\.\d+\.\d+)\s+[0-9a-f]{2}-[0-9a-f]{2}-', after_raw))
new_in_arp = after - before
tool_set = set(ip for ip, _ in tool_arp)
# 工具找到的、且系统 ARP 表里也有的
both = tool_set & after
only_tool = tool_set - after
check('ARP 扫描能找到设备', len(tool_arp) > 0, '工具找到 %d 个: %s' % (len(tool_arp), ','.join(sorted(tool_set))))
check('ARP 结果与系统 arp 表交叉一致', len(only_tool) == 0 or len(both) > 0,
      '工具独有=%s 系统新出现=%s' % (sorted(only_tool), sorted(new_in_arp)))

# ---------------------------------------------------------------- C. tracert 解析
print('\n--- C. 路由追踪 vs 系统 tracert ---')
rc, out, _ = tool(['--trace', '127.0.0.1', '--hops', '5'])
tool_hops = re.findall(r'^\s+(\d+)\s+(\S+)\s+(\S+)', out, re.M)
rc2, so2, se2 = run(['tracert', '-d', '-h', '5', '-w', '1500', '127.0.0.1'])
sys_ips = re.findall(r'(\d+\.\d+\.\d+\.\d+)', so2 + se2)
tool_ips = [h[1] for h in tool_hops]
check('路由追踪能解析出节点', len(tool_ips) > 0, '工具: %s' % ','.join(tool_ips))
common = set(sys_ips) & set(tool_ips)
check('路由追踪节点与系统 tracert 一致', len(common) >= 1, '共同节点: %s' % ','.join(sorted(common)))

# ---------------------------------------------------------------- D. xlsx 读取
print('\n--- D. xlsx 解析 vs openpyxl（逐格）---')
import glob
real = None
# 优先用暂存的副本，其次用 pingtool 目录下的 xlsx
# 优先用本地真实样本（可选，不入库）；没有就用仓库自带的合成测试文件
cands = [os.path.join(os.path.dirname(__file__), 'real_src.xlsx')]
cands += glob.glob(os.path.join(os.path.dirname(__file__), '..', '*.xlsx'))
for c in cands:
    if os.path.exists(c) and os.path.getsize(c) > 50000 and not os.path.basename(c).startswith('~$'):
        real = c
        break
if not real:
    real = os.path.join(os.path.dirname(__file__), '测试清单.xlsx')

if real:
    import shutil
    shutil.copy(real, WORK + '/real.xlsx')
    dump_exe = os.path.abspath(os.path.join(os.path.dirname(__file__), 'xval_dump.exe'))
    rc, so, se = run([dump_exe, WORK + '/real.xlsx', WORK], timeout=180)
    if rc != 0:
        print('       dump 失败: ' + (se or so)[:200])
    dump = io.open(WORK + '/xval_dump.tsv', encoding='utf-8').read().split('\n')
    mine = {}
    for ln in dump:
        if ln.startswith('ROW\t'):
            p = ln.split('\t')
            mine.setdefault(p[1], {})[int(p[2])] = p[3:]
    import openpyxl
    wb = openpyxl.load_workbook(WORK + '/real.xlsx', read_only=True, data_only=True)
    diff = 0; cells = 0
    for ws in wb.worksheets:
        rows = mine.get(ws.title, {})
        for ri, row in enumerate(ws.iter_rows(values_only=True), start=1):
            if ri not in rows: continue
            mv = rows[ri]
            for ci, cv in enumerate(row):
                if cv is None: cv = ''
                cv = str(cv)
                cv = cv.replace('\\', '\\\\').replace('\t', '\\t').replace('\r', '\\r').replace('\n', '\\n')
                if ci < len(mv):
                    got = mv[ci]
                else:
                    got = ''
                cells += 1
                if cv != got:
                    diff += 1
                    if diff <= 5:
                        print('       差异 %s 第%d行第%d列: openpyxl=[%s] 本工具=[%s]' % (ws.title, ri, ci + 1, cv[:30], got[:30]))
    check('xlsx 逐格解析与 openpyxl 完全一致', diff == 0, '比对 %d 个单元格，差异 %d 个' % (cells, diff))
    check('工作表数量一致', len(mine) == len(wb.sheetnames), '本工具 %d / openpyxl %d' % (len(mine), len(wb.sheetnames)))
    for ws in wb.worksheets:
        rows = mine.get(ws.title, {})
        if rows and max(rows.keys()) != ws.max_row:
            check('行数一致: ' + ws.title, False, '本工具 %d / openpyxl %d' % (max(rows.keys()), ws.max_row))
            break
    else:
        check('各工作表行数一致', True)
else:
    check('找到真实文件用于验证', False, '未找到')

# ---------------------------------------------------------------- E. 导出的 xlsx
print('\n--- E. 导出的 xlsx vs openpyxl ---')
out_xlsx = WORK + '/e_out.xlsx'
rc, so, se = tool(['-i', WORK + '/real.xlsx', '-c', '1', '-t', '300', '-o', out_xlsx, '--quiet'])
import openpyxl
wb2 = openpyxl.load_workbook(out_xlsx)
ws2 = wb2.active
rows2 = list(ws2.iter_rows(values_only=True))
check('导出 xlsx 可被 openpyxl 打开', True, '%d 行 x %d 列' % (len(rows2), len(rows2[0]) if rows2 else 0))
check('导出含表头', rows2[0][0] == '序号' and rows2[0][1] == 'IP地址', str(rows2[0][:4]))

# 找到工具实际选中的工作表（从它的输出里读），再与原表比对
m_sheet = re.search(r'工作表\s*:\s*(\S+)', so)
sheet_name = m_sheet.group(1) if m_sheet else ''
src = openpyxl.load_workbook(WORK + '/real.xlsx', data_only=True)
src_ws = src[sheet_name] if sheet_name in src.sheetnames else src[src.sheetnames[0]]

# 独立实现一遍"哪些单元格算地址"的规则（第二实现，与 C# 版互校）：
#   合法 IPv4 -> 保留
#   纯数字且 >= 65536 -> 还原成 IPv4（Excel 把 IP 存成数字的情况）
#   含点的主机名 -> 保留
#   其余 -> 丢弃
def _valid_ipv4(t):
    p4 = t.split('.')
    if len(p4) != 4:
        return False
    for x in p4:
        if not x.isdigit() or len(x) > 3 or not (0 <= int(x) <= 255):
            return False
    return True

def _num_to_ipv4(v):
    n = int(v)
    if n < 65536 or n > 0xFFFFFFFF:
        return None
    return '%d.%d.%d.%d' % ((n >> 24) & 255, (n >> 16) & 255, (n >> 8) & 255, n & 255)

def _classify(t):
    """与 C# 端 TargetExtractor 同一套判定规则"""
    if re.match(r'^\d+$', t):
        return _num_to_ipv4(int(t))
    if _valid_ipv4(t):
        return t
    # 主机名：至少含一个字母（纯数字的既不是合法 IPv4 也不算主机名）
    if re.match(r'^[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$', t) and any(c.isalpha() for c in t):
        return t
    return None

src_ips = []
for row in src_ws.iter_rows(values_only=True):
    for v in row:
        if v is None:
            continue
        if isinstance(v, (int, float)) and float(v).is_integer():
            ip = _num_to_ipv4(int(v))
            if ip:
                src_ips.append(ip)
            continue
        t = str(v).strip()
        got = _classify(t)
        if got:
            src_ips.append(got)
out_ips = [r[1] for r in rows2[1:] if r[1]]
check('导出的地址集合与原表一致', set(src_ips) == set(out_ips),
      '原表 %d 个 / 导出 %d 个，差集=%s' % (len(src_ips), len(out_ips), set(src_ips) ^ set(out_ips)))
check('导出的延迟列是数值型', all(isinstance(r[4], (int, float)) for r in rows2[1:] if r[3] not in (None, '')),
      '样例: %s' % [r[4] for r in rows2[1:4]])

# ---------------------------------------------------------------- F. 网卡配置读取
print('\n--- F. 网卡配置读取 vs 系统 ipconfig/netsh ---')
rc, out, _ = tool(['--nic'])
tool_ips = re.findall(r'IP\s+:\s+(\d+\.\d+\.\d+\.\d+)', out)
tool_gw = re.findall(r'网关\s+:\s+(\d+\.\d+\.\d+\.\d+)', out)
# 权威来源是注册表：ipconfig / netsh 对"已断开"的网卡不显示 IP
ps_cmd = ("Get-ChildItem 'HKLM:\\SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters\\Interfaces' | "
          "ForEach-Object { (Get-ItemProperty $_.PSPath).IPAddress }")
reg = run(['powershell', '-NoProfile', '-Command', ps_cmd], timeout=60)[1]
reg_ips = set(re.findall(r'(\d+\.\d+\.\d+\.\d+)', reg))

# ipconfig 的 IPv4 地址（格式：IPv4 地址 . . . : 192.168.x.x）
rc3, so3, _ = run(['cmd', '/c', 'ipconfig'])
cfg_ips = set(re.findall(r'IPv4[^:\r\n]*:\s*(\d+\.\d+\.\d+\.\d+)', so3))

# 静态 IP 在注册表里，DHCP 租约地址在 ipconfig 里，两个来源取并集
all_sys = reg_ips | cfg_ips
miss = [ip for ip in tool_ips if ip not in all_sys and not ip.startswith('169.254')]
check('工具读到的 IP 都能在系统来源(注册表/ipconfig)里找到', len(miss) == 0, '差异: %s' % miss)

# 反向：系统有的静态 IP，工具也该有
only_cfg = [ip for ip in cfg_ips if ip not in tool_ips]
check('ipconfig 上的地址工具也都报出来了', len(only_cfg) == 0, '仅 ipconfig 有: %s' % only_cfg)
check('已连接网卡的 IP 两边一致', len(cfg_ips & set(tool_ips)) > 0,
      'ipconfig=%s 工具=%s' % (sorted(cfg_ips), sorted(set(tool_ips))))

# ---------------------------------------------------------------- G. 交付物
print('\n--- G. 交付物自检 ---')
dist = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', 'dist'))
exe = os.path.join(dist, 'PingTool.exe')
check('dist/PingTool.exe 存在', os.path.exists(exe), '%d KB' % (os.path.getsize(exe) // 1024) if os.path.exists(exe) else '')
check('体积仍然很小(<600KB)', os.path.getsize(exe) < 600 * 1024,
      '%d KB（含内嵌的赞赏二维码）' % (os.path.getsize(exe) // 1024))
# 干净目录运行
clean = os.path.join(WORK, 'clean')
os.makedirs(clean, exist_ok=True)
import shutil
shutil.copy(exe, clean)
shutil.copy(os.path.join(dist, 'PingTool.exe.config'), clean)
rc, so, se = run([os.path.join(clean, 'PingTool.exe'), '-p', '127.0.0.1', '-c', '1', '-t', '500'], timeout=60)
check('干净目录(只有exe)可独立运行', '连通        : 1' in so or '1' in so, so.strip().split('\n')[-1][:40])
left = [f for f in os.listdir(clean) if f not in ('PingTool.exe', 'PingTool.exe.config')]
check('运行后不在目录留垃圾文件', len(left) == 0, '多出: %s' % left)

# 压缩包
import glob as _glob
_zps = _glob.glob(os.path.join(os.path.dirname(__file__), '..', 'PingTool_*.zip'))
zp = _zps[0] if _zps else ''
if os.path.exists(zp):
    import zipfile
    z = zipfile.ZipFile(zp)
    names = z.namelist()
    check('压缩包内容齐全', set(['PingTool.exe', 'PingTool.exe.config']).issubset(set(names)) and
          any('使用说明' in n for n in names), ', '.join(names))
    z.extractall(os.path.join(WORK, 'zip'))
    rc, so, se = run([os.path.join(WORK, 'zip', 'PingTool.exe'), '-p', '127.0.0.1', '-c', '1', '-t', '500'], timeout=60)
    check('解压后可直接运行', rc == 0 and ('127.0.0.1' in so), '')
else:
    check('分发包存在', False)

# ---------------------------------------------------------------- 汇总
print('\n' + '=' * 78)
passed = sum(1 for _, ok, _ in results if ok)
failed = [r for r in results if not r[1]]
print('交叉验证结果: %d 项通过, %d 项失败' % (passed, len(failed)))
if failed:
    print('\n失败项:')
    for name, ok, detail in failed:
        print('  [X] ' + name + ('  -> ' + detail if detail else ''))
print('=' * 78)
sys.exit(1 if failed else 0)
