using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;

namespace PingTool
{
    /// <summary>
    /// ICMP / TCP 批量探测引擎。
    /// 使用 System.Net.NetworkInformation.Ping（Windows 走 IcmpSendEcho2 API，非管理员即可发 ICMP）。
    /// </summary>
    public class PingEngine
    {
        private PingOptions _opt;
        private CancellationToken _token;

        public void Run(IList<string> targets, PingOptions opt, CancellationToken token,
                        Action<ProbeResultRow> onRow, Action<int> onProgress)
        {
            _opt = opt;
            _token = token;

            int total = targets.Count;
            if (total == 0) { if (onProgress != null) onProgress(0); return; }

            var queue = new ConcurrentQueue<KeyValuePair<int, string>>();
            for (int i = 0; i < total; i++) queue.Enqueue(new KeyValuePair<int, string>(i + 1, targets[i]));

            int done = 0;
            int workerCount = Math.Max(1, Math.Min(opt.Concurrency, total));

            var threads = new List<Thread>();
            for (int w = 0; w < workerCount; w++)
            {
                var t = new Thread(delegate()
                {
                    // 每个线程独占一个 Ping 实例（Ping 不支持并发调用同一实例）
                    Ping ping = null;
                    try
                    {
                        while (true)
                        {
                            KeyValuePair<int, string> item;
                            if (!queue.TryDequeue(out item)) break;
                            if (_token.IsCancellationRequested) break;

                            ProbeResultRow row = ProbeOne(ping, ref ping, item.Value);
                            row.Index = item.Key;
                            int finished = Interlocked.Increment(ref done);
                            if (onRow != null) onRow(row);
                            if (onProgress != null) onProgress(finished);
                        }
                    }
                    finally
                    {
                        if (ping != null) { try { ping.Dispose(); } catch { } }
                    }
                });
                t.IsBackground = true;
                t.Name = "ping-" + w;
                threads.Add(t);
                t.Start();
            }

            foreach (Thread t in threads) t.Join();
            if (onProgress != null) onProgress(total);
        }

        private ProbeResultRow ProbeOne(Ping ping, ref Ping pingRef, string address)
        {
            var row = new ProbeResultRow();
            row.Address = address;
            var sw = Stopwatch.StartNew();

            try
            {
                if (_opt.TcpOnly)
                {
                    DoTcpProbe(row);
                }
                else
                {
                    DoIcmpProbe(row, address, ping, ref pingRef);
                    if (!row.Success && _opt.TcpFallback && _opt.TcpPorts.Length > 0)
                    {
                        bool icmpOk = row.Success;
                        DoTcpProbe(row);
                        if (row.Success && !icmpOk)
                            row.Detail = "ICMP 不可用，" + row.Detail;
                    }
                }
            }
            catch (Exception ex)
            {
                row.Success = false;
                row.Status = ProbeStatus.Unknown;
                row.StatusText = "异常";
                row.Detail = ex.Message;
            }

            sw.Stop();
            row.ElapsedMs = sw.ElapsedMilliseconds;
            return row;
        }

        private void DoIcmpProbe(ProbeResultRow row, string address, Ping ping, ref Ping pingRef)
        {
            if (pingRef == null)
            {
                pingRef = new Ping();
            }
            ping = pingRef;

            int count = Math.Max(1, _opt.Count);
            int timeout = Math.Max(1, Math.Min(65500, _opt.TimeoutMs));

            long min = long.MaxValue, max = 0, total = 0;
            int received = 0;
            IPStatus lastStatus = IPStatus.Unknown;
            string lastDetail = "";
            SocketException lastSocketError = null;

            for (int i = 0; i < count; i++)
            {
                if (_token.IsCancellationRequested) break;
                PingReply reply;
                try
                {
                    reply = ping.Send(address, timeout);
                }
                catch (PingException pe)
                {
                    lastStatus = IPStatus.Unknown;
                    lastDetail = DescribePingException(pe);
                    lastSocketError = pe.InnerException as SocketException;
                    row.Sent++;
                    continue;
                }
                catch (Exception ex)
                {
                    lastStatus = IPStatus.Unknown;
                    lastDetail = ex.Message;
                    row.Sent++;
                    continue;
                }

                row.Sent++;
                lastStatus = reply.Status;
                if (reply.Status == IPStatus.Success)
                {
                    received++;
                    long rtt = reply.RoundtripTime;
                    if (rtt < min) min = rtt;
                    if (rtt > max) max = rtt;
                    total += rtt;
                }
                else if (reply.Status == IPStatus.TimedOut)
                {
                    lastDetail = "超时";
                }
                else
                {
                    lastDetail = reply.Status.ToString();
                    if (reply.Address != null && reply.Address.AddressFamily == AddressFamily.InterNetwork)
                        lastDetail += " (" + reply.Address.ToString() + ")";
                }
            }

            row.Received = received;
            row.LossPercent = row.Sent == 0 ? 100 : (double)(row.Sent - received) / row.Sent * 100.0;

            if (received > 0)
            {
                row.Success = true;
                row.Status = ProbeStatus.Success;
                row.StatusText = "通";
                row.MinMs = min == long.MaxValue ? -1 : min;
                row.MaxMs = max;
                row.AvgMs = (double)total / received;
                row.Detail = received == row.Sent ? "全部回应" : ("部分丢包，" + lastDetail);
            }
            else
            {
                row.Success = false;
                if (lastStatus == IPStatus.TimedOut)
                {
                    row.Status = ProbeStatus.Timeout;
                    row.StatusText = "超时";
                }
                else if (lastStatus == IPStatus.DestinationHostUnreachable ||
                         lastStatus == IPStatus.DestinationNetworkUnreachable ||
                         lastStatus == IPStatus.DestinationUnreachable ||
                         lastStatus == IPStatus.DestinationProhibited)
                {
                    row.Status = ProbeStatus.Unreachable;
                    row.StatusText = "不可达";
                }
                else if (lastSocketError != null)
                {
                    row.Status = ProbeStatus.Unreachable;
                    row.StatusText = DescribeSocketError(lastSocketError);
                }
                else
                {
                    row.Status = ProbeStatus.Unknown;
                    row.StatusText = "失败";
                }
                if (lastDetail.Length == 0) lastDetail = row.StatusText;
                row.Detail = lastDetail;
            }
        }

        /// <summary>把 PingException 展开成可读的原因</summary>
        private static string DescribePingException(PingException pe)
        {
            SocketException se = pe.InnerException as SocketException;
            if (se != null)
                return DescribeSocketError(se) + "（" + se.SocketErrorCode + "）";
            Win32Exception we = pe.InnerException as Win32Exception;
            if (we != null)
                return DescribeWin32Error(we);
            if (pe.InnerException != null)
                return pe.InnerException.Message;
            return pe.Message;
        }

        /// <summary>
        /// ICMP 被拦截时 Windows 走的是 IP_STATUS 错误码（0x2Bxx），
        /// 这里翻译成能直接指导下一步的结论。
        /// </summary>
        private static string DescribeWin32Error(Win32Exception we)
        {
            int code = we.NativeErrorCode;
            if (code == 0x2B2) return "主机不可达";
            if (code == 0x2B3) return "网络不可达";
            if (code == 0x2B4) return "协议不可达";
            if (code == 0x2B5) return "端口不可达";
            if (code == 0x2BA) return "TTL 超时";
            if ((code & 0xFF00) == 0x2B00)
                return "ICMP 被拒绝（错误码 " + code + "）：目标很可能禁用了 ICMP 或被防火墙拦截，可用 --tcp-fallback --ports 80,443 复测";
            return "系统错误(" + code + "): " + we.Message;
        }

        /// <summary>把 socket 错误翻译成中文结论</summary>
        private static string DescribeSocketError(SocketException se)
        {
            switch (se.SocketErrorCode)
            {
                case SocketError.HostUnreachable: return "主机不可达";
                case SocketError.NetworkUnreachable: return "网络不可达";
                case SocketError.TimedOut: return "超时";
                case SocketError.AccessDenied: return "权限不足（可能需要管理员）";
                case SocketError.ConnectionRefused: return "连接被拒绝";
                case SocketError.HostNotFound: return "主机名无法解析";
                case SocketError.NetworkDown: return "网络不可用";
                case SocketError.NetworkReset: return "连接被重置";
                case SocketError.AddressNotAvailable: return "地址不可用";
                default: return "网络错误(" + se.SocketErrorCode + ")";
            }
        }

        private void DoTcpProbe(ProbeResultRow row)
        {
            if (_opt.TcpPorts.Length == 0)
            {
                row.Success = false;
                row.Status = ProbeStatus.Invalid;
                row.StatusText = "未配置端口";
                row.Detail = "TCP 探测需要指定端口（--ports 80,443）";
                row.Sent = 0;
                row.Received = 0;
                row.LossPercent = 100;
                return;
            }

            int timeout = Math.Max(1, Math.Min(60000, _opt.TcpTimeoutMs));
            bool anyOpen = false;
            var opened = new List<string>();
            var closed = new List<string>();

            for (int i = 0; i < _opt.TcpPorts.Length; i++)
            {
                if (_token.IsCancellationRequested) break;
                int port = _opt.TcpPorts[i];
                row.Sent++;
                bool ok = TcpProbeSingle(row.Address, port, timeout);
                if (ok)
                {
                    row.Received++;
                    anyOpen = true;
                    opened.Add(port.ToString());
                }
                else
                {
                    closed.Add(port.ToString());
                }
            }

            // TCP 没有"丢包"概念：任一端口连通即视为 0% 丢包，全部不通才是 100%
            row.LossPercent = anyOpen ? 0 : 100;
            row.Success = anyOpen;
            if (anyOpen)
            {
                row.Status = ProbeStatus.Success;
                row.StatusText = "通(TCP)";
                row.MinMs = -1;
                row.AvgMs = -1;
                row.MaxMs = -1;
                row.Detail = "开放端口: " + string.Join(",", opened.ToArray());
            }
            else
            {
                row.Status = ProbeStatus.Timeout;
                row.StatusText = "端口未开放";
                row.Detail = "已尝试端口: " + string.Join(",", closed.ToArray());
            }
        }

        private bool TcpProbeSingle(string host, int port, int timeoutMs)
        {
            TcpClient client = null;
            try
            {
                client = new TcpClient();
                IAsyncResult ar = client.BeginConnect(host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs, false))
                {
                    try { client.Close(); } catch { }
                    return false;
                }
                client.EndConnect(ar);
                return client.Connected;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                if (client != null) { try { client.Close(); } catch { } }
            }
        }
    }
}
