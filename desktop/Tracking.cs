using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Data = System.Collections.Generic.Dictionary<string,object>;

namespace ForkGauge {
    partial class Desk {
        readonly DispatcherTimer liveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        Process monitor;
        bool tracking, liveBusy, repaint;
        int generation;
        string waiting;
        static readonly byte[] NextLine = Encoding.UTF8.GetBytes("next\n");

        FrameworkElement SourceTag() {
            if (tracking) return Tag(session == null ? "等待记录" : "跟踪中");
            if (frozen) return Tag("已暂停");
            if (HasSession) return Tag("已选会话");
            return Tag(SnapshotsOnly ? "独立报告" : session == null ? "未选择对话" : "合成示例");
        }
        FrameworkElement LiveBanner() {
            if (session != null) {
                var scope = grant != null ? "已锁定项目内的会话" : Str(session, "detected") == "current" ? "指定线程" : "最近更新，可能切换项目";
                var suffix = Flag(session, "pending") ? "  ·  末行未写完，等待补全" : "  ·  每 3 秒检查";
                return Note(scope + "  ·  " + Str(session, "label") + suffix);
            }
            var reason = grant != null ? ProjectWait(waiting) : waiting == "thread-missing" ? "指定的会话暂未找到，未切换到其他项目。" :
                waiting == "waiting" ? "正在等待第一条完整记录。" :
                waiting == "no-session" ? "尚未找到本机 Codex 会话。可以启动一次工作，或直接选择文件。" :
                waiting == "too-large" ? "此会话超过 64 MiB 跟踪上限。可暂停跟踪后手动选择文件。" :
                waiting == "unreadable" ? "暂时无法读取记录。请检查会话目录及文件格式。" : "正在本机查找会话。";
            return Note(reason + " 每 3 秒重试，可随时暂停。", waiting == "unreadable" || waiting == "too-large");
        }
        void ToggleLive() {
            if (tracking) { Freeze(); return; }
            if (grant != null) { StartProject(); return; }
            var target = String.IsNullOrEmpty(Environment.GetEnvironmentVariable("CODEX_THREAD_ID"))
                ? "将跟踪最近更新的 Codex 会话，可能随后台活动切换到其他项目。"
                : "只跟踪启动时指定的 Codex 线程，找不到时会等待。";
            var warning = accepted.Length > 0 || minutes.Length > 0 ? "\n本次未设为参照的验收登记将清空。" : "";
            if (MessageBox.Show(this, target + "\n每 3 秒检查本机会话目录。为识别重复操作，程序在内存中解析所选会话的命令和输出。不会上传或写回，暂停即停止读取。" +
                warning + "\n\n只想检查某个项目时可取消，再点“选择会话”。", "开始本地跟踪",
                MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK) BeginTracking();
        }
        void BeginTracking() {
            StopLive();
            recent = null;
            SetSession(null);
            ResetScenario();
            tracking = true;
            waiting = null;
            ShowPage(0);
            liveTimer.Start();
            LiveTick();
        }
        void Freeze() {
            PauseProject();
            if (session == null) { ShowPage(5); return; }
            else frozen = true;
            ShowPage(page);
        }
        void ReleaseMonitor() {
            var child = monitor;
            monitor = null;
            if (child == null) return;
            try {
                child.StandardInput.Close();
                if (!child.WaitForExit(150)) child.Kill();
            } catch (InvalidOperationException) {
            } catch (IOException) {
            } catch (System.ComponentModel.Win32Exception) {
            } finally { child.Dispose(); }
        }
        void StopLive() {
            generation++;
            tracking = liveBusy = repaint = false;
            liveTimer.Stop();
            ReleaseMonitor();
        }
        async void LiveTick() {
            if (!tracking || liveBusy || !surface.IsEnabled) return;
            liveBusy = true;
            int ticket = generation;
            try {
                if (monitor == null) {
                    var config = EngineConfig(true);
                    if (grant != null) config.Arguments = "src/workbench.mjs --project-watch";
                    monitor = Process.Start(config);
                    monitor.BeginErrorReadLine();
                    if (grant != null) {
                        var binding = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(WatchBinding) + "\n");
                        await monitor.StandardInput.BaseStream.WriteAsync(binding,0,binding.Length);
                        if (ticket != generation) return;
                    }
                }
                var stream = monitor.StandardInput.BaseStream;
                var command = grant == null ? NextLine :
                    Encoding.UTF8.GetBytes((HoldProject ? "hold:" : "next:") + grant.Key + "\n");
                await stream.WriteAsync(command, 0, command.Length);
                await stream.FlushAsync();
                if (ticket != generation) return;
                var response = monitor.StandardOutput.ReadLineAsync();
                if (await Task.WhenAny(response, Task.Delay(grant == null ? 15000 : 90000)) != response) throw new TimeoutException();
                if (ticket != generation) return;
                var line = await response;
                if (line == null) throw new EndOfStreamException();
                if (ticket == generation) ApplyReading(new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.Deserialize<Data>(line));
            } catch (Exception) {
                if (ticket != generation) return;
                ReleaseMonitor();
                ApplyReading(new Data { { "available", false }, { "reason", "unreadable" } });
            } finally {
                if (ticket == generation) liveBusy = false;
            }
        }
        void ApplyReading(Data value) {
            if (!tracking) return;
            var previousProject = grant;
            bool hadSession = session != null;
            if (grant != null && AcceptProject(value)) return;
            if (!Flag(value, "available")) {
                var reason = Str(value, "reason");
                if (session != null || waiting != reason) {
                    waiting = reason;
                    SetSession(null);
                    ResetScenario();
                    repaint = true;
                }
            } else if (!Flag(value, "unchanged")) {
                if (Flag(value, "newSession") && session != null) ResetScenario();
                waiting = null;
                SetSession(value);
                repaint = true;
            }
            if (grant != null) UpdateProjectText();
            // Rebuild the navigation only after applying the new session. A
            // scope change must clear the old view even on the start page.
            bool navigationChanged = grant != null && page == 5 && hadSession != (session != null) && !HoldProject;
            if (previousProject != grant || (navigationChanged || repaint && page < 5) &&
                surface.IsEnabled && !(Keyboard.FocusedElement is TextBox)) {
                repaint = false;
                Draw();
            }
        }
    }
}
