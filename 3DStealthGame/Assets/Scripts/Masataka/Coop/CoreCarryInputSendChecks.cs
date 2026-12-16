#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

public static class CoreCarryInputSendChecks
{
    [MenuItem("Tools/CORE CARRY/入力送信周期の自己テスト")]
    public static void Run()
    {
        var clock = new CoopInputSendClock(); int count = 0;
        for (int frame = 0; frame < 600; frame++)
            if (clock.ShouldSend(frame / 60.0, false)) count++;
        Require(count >= 495 && count <= 505, "60FPS/10秒で約500回送信: " + count);
        clock.Reset();
        Require(clock.ShouldSend(0, false), "初回を送信");
        Require(!clock.ShouldSend(0.005, false), "保持中の定期送信を待つ");
        Require(clock.ShouldSend(0.006, true), "押し始めは送信時刻を待たない");
        Require(clock.ShouldSend(0.007, true), "停止・反転も送信時刻を待たない");
        Require(!clock.ShouldSend(0.008, false), "入力が同じなら余分に送信しない");
        Require(clock.ShouldSend(10, false), "長い停止後は最新入力を1回送信");
        Require(!clock.ShouldSend(10, false), "停止中の過去分をまとめて送信しない");
        clock.Reset(); Require(clock.ShouldSend(10, false), "復帰後の最初の入力も即送信");
        Debug.Log("[InputSend] 自己テスト完了: 周期維持、押し始め/停止/反転、長時間停止、復帰");
    }
    private static void Require(bool ok, string message)
    { if (!ok) throw new Exception("[InputSend] " + message); }
}
#endif
