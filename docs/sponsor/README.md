# 赞赏页说明

程序内最后一个页签是【赞赏】，收款码图片在**编译时以资源形式嵌进 exe**，
源码仓库里**不包含任何图片**。

## 目录结构

```
sponsor/                      ← 本目录（已在 .gitignore 里，不会进仓库）
├─ wechat.jpg                你的微信收款码整屏截图（原始素材，仅留底）
├─ alipay.jpg                你的支付宝收款码整屏截图（原始素材，仅留底）
├─ wechat.png                裁好的二维码（编译时嵌进 exe）
└─ alipay.png                裁好的二维码（编译时嵌进 exe）
```

## 换收款码的步骤

1. 重新截图（微信/支付宝的收款码页面），存成 `sponsor\wechat.jpg` / `sponsor\alipay.jpg`
2. 裁出二维码（去掉标题、页脚和姓名文字）：
   ```cmd
   python tools\crop_qr.py sponsor\wechat.jpg sponsor\wechat.png
   python tools\crop_qr.py sponsor\alipay.jpg  sponsor\alipay.png
   ```
   > 需要 Pillow：`pip install pillow`（只在你自己换码时需要，目标用户不需要）
3. 重新编译：
   ```cmd
   build.cmd
   ```
4. 重新打包：
   ```cmd
   python make_package.py
   ```

## 裁剪脚本做了什么

- 用"近黑像素密度"定位二维码（黑白高频区域，文字和纯色背景密度低得多）
- 保留二维码四周的**静区**（白边），保证能扫出来
- 把二维码**下边缘以下的深色文字涂白**（比如微信收款码下方的姓名）
- 中心那个小照片是微信/支付宝个人收款码自带的，裁不掉

## 注意事项

1. **图片永远不要提交进 git**。`.gitignore` 里已经有 `sponsor/`，
   但如果你手工 `git add -f` 了，图片就进历史了，改起来很麻烦。
2. **不要在二维码上写姓名、手机号**。图片会被搜索引擎收录。
3. **公开仓库里的 exe 带收款码是正常的**——想让别人扫码赞赏就需要它。
   别人能从 exe 里提取出图片（资源没加密），但**改不了你发布的那个 exe**。
