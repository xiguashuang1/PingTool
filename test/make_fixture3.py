# -*- coding: utf-8 -*-
"""
生成"标准 Excel/WPS 格式"的 xlsx：用 sharedStrings 共享字符串（t="s"），
而不是 openpyxl 那种内联字符串（t="inlineStr"）。
这是真实 Excel / WPS 保存文件的写法，必须单独覆盖，
否则解析器在真实文件上失效而测试却全绿。

注意：地址一律使用 RFC 5737 文档保留段（192.0.2.x），
不使用任何真实项目地址。
"""
import zipfile

SS = []          # 共享字符串表
def s(text):
    if text not in SS:
        SS.append(text)
    return SS.index(text)

rows = [
    ["序号", "IP地址", "位置", "状态"],
    [1, "192.0.2.10", "A座机房", "通"],
    [2, "192.0.2.11", "A座机房", "不通"],
    [3, "192.0.2.20", "B座机房", "通"],
    [4, "198.51.100.0/24", "网段", ""],
    [5, "192.0.2.30（网关）", "A座机房", "通"],
    [6, "192.0.2.31:8080", "A座机房", ""],
    [7, "", "", ""],
]

def cell(ref, value):
    if isinstance(value, str):
        return '<c r="%s" t="s"><v>%d</v></c>' % (ref, s(value))
    if isinstance(value, int):
        return '<c r="%s"><v>%d</v></c>' % (ref, value)
    return '<c r="%s"/>' % ref

def colname(i):
    sname = ""
    i += 1
    while i > 0:
        i, rem = divmod(i - 1, 26)
        sname = chr(65 + rem) + sname
    return sname

sheet_rows = []
for ri, row in enumerate(rows, start=1):
    cs = "".join(cell(colname(ci) + str(ri), v) for ci, v in enumerate(row) if v != "")
    sheet_rows.append('<row r="%d">%s</row>' % (ri, cs))

sheet_xml = (
    '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
    '<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">'
    '<dimension ref="A1:D8"/><sheetData>' + "".join(sheet_rows) + '</sheetData></worksheet>'
)

# 追加一条富文本共享字符串（<si><r><t>..</t></r></si>），模拟带格式的单元格
rich = "富文本地址"
SS.append(rich)
rich_idx = len(SS) - 1

shared_xml = (
    '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
    '<sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" count="%d" uniqueCount="%d">'
    % (len(SS), len(SS))
    + "".join('<si><t>%s</t></si>' % t.replace("&", "&amp;").replace("<", "&lt;") for t in SS[:-1])
    + '<si><r><rPr><b/></rPr><t>%s</t></r></si>' % rich
    + '</sst>'
)

workbook_xml = (
    '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
    '<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" '
    'xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">'
    '<sheets><sheet name="设备表" sheetId="1" r:id="rId1"/></sheets></workbook>'
)

workbook_rels = (
    '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
    '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
    '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>'
    '<Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings" Target="sharedStrings.xml"/>'
    '</Relationships>'
)

root_rels = (
    '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
    '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
    '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>'
    '</Relationships>'
)

content_types = (
    '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
    '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">'
    '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>'
    '<Default Extension="xml" ContentType="application/xml"/>'
    '<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>'
    '<Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>'
    '<Override PartName="/xl/sharedStrings.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml"/>'
    '</Types>'
)

with zipfile.ZipFile("test/共享字符串.xlsx", "w", zipfile.ZIP_DEFLATED) as z:
    z.writestr("[Content_Types].xml", content_types)
    z.writestr("_rels/.rels", root_rels)
    z.writestr("xl/workbook.xml", workbook_xml)
    z.writestr("xl/_rels/workbook.xml.rels", workbook_rels)
    z.writestr("xl/sharedStrings.xml", shared_xml)
    z.writestr("xl/worksheets/sheet1.xml", sheet_xml)

print("ok, sharedStrings =", len(SS), " rich_idx =", rich_idx)
