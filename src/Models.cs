using System;
using System.Collections.Generic;

namespace PingTool
{
    /// <summary>探测结果类型</summary>
    public enum ProbeStatus
    {
        Success,       // 通
        Timeout,       // 超时
        Unreachable,   // 不可达
        Unknown,       // 未知 / 解析失败
        Invalid        // 地址非法
    }

    /// <summary>单个目标的探测参数</summary>
    public class PingOptions
    {
        public int Count = 4;
        public int TimeoutMs = 1000;
        public int Concurrency = 50;
        public int TcpTimeoutMs = 2000;

        /// <summary>TCP 探测端口；为空表示只做 ICMP</summary>
        public int[] TcpPorts = new int[0];

        /// <summary>ICMP 失败后是否回退到 TCP 探测</summary>
        public bool TcpFallback = false;

        /// <summary>只做 TCP 探测（跳过 ICMP）</summary>
        public bool TcpOnly = false;
    }

    /// <summary>单个目标的探测结果行</summary>
    public class ProbeResultRow
    {
        public int Index;
        public string Address = "";
        public bool Success;
        public ProbeStatus Status = ProbeStatus.Unknown;
        public string StatusText = "";
        public double MinMs = -1;
        public double AvgMs = -1;
        public double MaxMs = -1;
        public int Sent;
        public int Received;
        public double LossPercent = 100;
        public string Detail = "";
        public long ElapsedMs;

        public string MinMsText { get { return MinMs < 0 ? "-" : MinMs.ToString("0"); } }
        public string AvgMsText { get { return AvgMs < 0 ? "-" : AvgMs.ToString("0.0"); } }
        public string MaxMsText { get { return MaxMs < 0 ? "-" : MaxMs.ToString("0"); } }
        public string LossText { get { return LossPercent.ToString("0.#"); } }
    }

    /// <summary>一次批量任务</summary>
    public class BatchResult
    {
        public List<ProbeResultRow> Rows = new List<ProbeResultRow>();
        public int Total;
        public int SuccessCount;
        public int FailCount;
        public long ElapsedMs;

        public double AvgLoss
        {
            get
            {
                if (Rows.Count == 0) return 0;
                double s = 0;
                for (int i = 0; i < Rows.Count; i++) s += Rows[i].LossPercent;
                return s / Rows.Count;
            }
        }
    }
}
