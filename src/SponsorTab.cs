using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace PingTool
{
    /// <summary>
    /// 【赞赏】页签。
    ///
    /// 收款码图片在**编译时**以资源形式嵌进 exe（build.cmd 的 /resource 参数），
    /// 源码仓库里不包含任何图片，因此：
    ///   · 公开仓库里看不到收款码
    ///   · 拿到的 exe 里的码改不了（改 exe 等于伪造工具）
    ///
    /// 资源缺失时（比如从源码自行编译且没放图片），页签显示占位说明，不影响程序运行。
    /// </summary>
    public static class SponsorTab
    {
        private const string ResWechat = "PingTool.sponsor.wechat";
        private const string ResAlipay = "PingTool.sponsor.alipay";
        private const string ResBuildInfo = "PingTool.buildinfo";

        /// <summary>赞助说明文案</summary>
        public const string Text = "如果这个工具帮到你了，欢迎扫码赞助支持我继续开发 ↓";

        /// <summary>构造【赞赏】页签</summary>
        public static TabPage Create()
        {
            var page = new TabPage("赞赏");
            page.Padding = new Padding(0);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(16, 14, 16, 10)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // 说明文字
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // 二维码
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // 提示
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F)); // 版本信息

            // ---- 说明文字 ----
            var lbl = new Label
            {
                Text = Text,
                AutoSize = true,
                Anchor = AnchorStyles.None,
                Font = new Font("Microsoft YaHei UI", 11F),
                ForeColor = Color.FromArgb(40, 55, 75),
                Margin = new Padding(0, 4, 0, 12)
            };
            var line = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(0)
            };
            line.Controls.Add(lbl);
            root.Controls.Add(line, 0, 0);

            // ---- 二维码 ----
            var row = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(0)
            };

            Image wechat = LoadImage(ResWechat);
            Image alipay = LoadImage(ResAlipay);

            if (wechat == null && alipay == null)
            {
                var none = new Label
                {
                    Text = "（本版本未包含赞赏码）",
                    AutoSize = true,
                    ForeColor = Color.Gray,
                    Margin = new Padding(0, 20, 0, 0)
                };
                row.Controls.Add(none);
            }
            else
            {
                if (wechat != null) row.Controls.Add(MakeQrBox(wechat, "微信", ResWechat));
                if (alipay != null) row.Controls.Add(MakeQrBox(alipay, "支付宝", ResAlipay));
            }
            root.Controls.Add(row, 0, 1);

            // ---- 操作提示 ----
            var tip = new Label
            {
                Text = "提示：点击二维码可复制原图，方便直接粘贴到微信/支付宝；也可用手机扫描。",
                AutoSize = true,
                ForeColor = Color.Gray,
                Margin = new Padding(0, 10, 0, 0)
            };
            root.Controls.Add(tip, 0, 2);

            // ---- 版本信息 ----
            var ver = new Label
            {
                Text = BuildInfoText(),
                AutoSize = true,
                ForeColor = Color.DarkSlateGray,
                Font = new Font("Microsoft YaHei UI", 9F),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
                Margin = new Padding(0, 8, 0, 0)
            };
            root.Controls.Add(ver, 0, 3);

            page.Controls.Add(root);
            return page;
        }

        private static Control MakeQrBox(Image img, string title, string resName)
        {
            var box = new PictureBox
            {
                Image = img,
                SizeMode = PictureBoxSizeMode.Zoom,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White,
                Margin = new Padding(4, 4, 28, 4),
                Cursor = Cursors.Hand,
                Tag = resName
            };
            // 按高度等比缩放显示（点一下复制的是原始分辨率，不受显示缩放影响）
            int dispH = 400;
            int dispW = (int)(img.Width * (double)dispH / img.Height);
            box.Size = new Size(dispW, dispH);

            var caption = new Label
            {
                Text = title,
                AutoSize = true,
                Anchor = AnchorStyles.None,
                ForeColor = Color.DarkSlateGray,
                Margin = new Padding(0, 4, 0, 0)
            };

            var holder = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(0)
            };
            holder.Controls.Add(box);
            holder.Controls.Add(caption);

            box.Click += delegate
            {
                try
                {
                    Clipboard.SetImage(img);
                    MessageBox.Show("已复制" + title + "收款码原图，可直接粘贴到聊天窗口。",
                        "已复制", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("复制失败: " + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };

            return holder;
        }

        private static Image LoadImage(string resName)
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream(resName))
                {
                    if (s == null) return null;
                    using (MemoryStream ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        ms.Position = 0;
                        using (Image img = Image.FromStream(ms))
                        {
                            // 从流里读出的图不能直接用（流关闭后失效），复制一份
                            return new Bitmap(img);
                        }
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>版本与构建时间（编译时写入资源）</summary>
        private static string BuildInfoText()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream(ResBuildInfo))
                {
                    if (s == null) return "PingTool";
                    using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                    {
                        string txt = sr.ReadToEnd().Trim();
                        string[] parts = txt.Split('|');
                        if (parts.Length >= 2)
                            return "PingTool v" + parts[0].Trim() + "  ·  构建于 " + parts[1].Trim();
                        return "PingTool v" + txt;
                    }
                }
            }
            catch
            {
                return "PingTool";
            }
        }
    }
}
