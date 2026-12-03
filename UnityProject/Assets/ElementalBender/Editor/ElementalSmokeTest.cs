#if UNITY_EDITOR
using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEditor;
using UnityEngine;

// Run Unity with -batchmode -executeMethod ElementalSmokeTest.Run (without -quit).
[InitializeOnLoad]
public static class ElementalSmokeTest {
    const string Flag="ElementalBender.Smoke";
    static double start;
    static int phase, casts;
    static ElementalReceiver receiver;
    static string session;
    static ElementalSmokeTest() {
        if(SessionState.GetBool(Flag,false)) {
            start=EditorApplication.timeSinceStartup;
            EditorApplication.update+=Tick;
            Application.logMessageReceived+=Log;
        }
    }
    public static void Run() {
        CreateDemoScene.CreateBatch();
        SessionState.SetBool(Flag,true);
        start=EditorApplication.timeSinceStartup;
        EditorApplication.update-=Tick;
        EditorApplication.update+=Tick;
        Application.logMessageReceived+=Log;
    }
    static void Log(string message,string stack,LogType type) {
        if(type==LogType.Exception || type==LogType.Error) Finish(1,"Runtime error: "+message+"\n"+stack);
    }
    static void Tick() {
        if(EditorApplication.timeSinceStartup-start>60) {Finish(1,"Play-mode timeout");return;}
        if(!EditorApplication.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode &&
           !EditorApplication.isCompiling && !EditorApplication.isUpdating &&
           System.IO.File.Exists("Assets/TextMesh Pro/Resources/TMP Settings.asset")) {
            EditorApplication.EnterPlaymode();
            return;
        }
        if(!EditorApplication.isPlaying || Time.time<0.5f) return;
        if(!receiver) {
            receiver=UnityEngine.Object.FindAnyObjectByType<ElementalReceiver>();
            if(!receiver) {Finish(1,"Receiver missing");return;}
            receiver.Cast+=_=>casts++;
            session=Guid.NewGuid().ToString("N");
        }
        string[] labels={"FIRE","WATER","AIR","EARTH"};
        // The duel starts after a 2.4 s intro; throw one bolt of each element after that.
        if(phase<4 && Time.time>3f+phase*1.2f) {
            var packet=new ElementPacket {version=1,session=session,seq=phase+1,
                sent_unix_ms=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),element=labels[phase],hands=1,action="ATTACK"};
            using(var sender=new UdpClient()) {
                byte[] bytes=Encoding.UTF8.GetBytes(JsonUtility.ToJson(packet));
                for(int n=0;n<3;n++) sender.Send(bytes,bytes.Length,new IPEndPoint(IPAddress.Loopback,5055));
            }
            phase++;
        }
        if(phase==4 && Time.time>9) {
            if(casts!=4) {Finish(1,"Expected 4 casts, got "+casts);return;}
            var arena=UnityEngine.Object.FindAnyObjectByType<ElementalArena>();
            if(!arena || !UnityEngine.Object.FindAnyObjectByType<BattlePresentation>()) {Finish(1,"HUD/arena missing");return;}
            int opponents=0;
            foreach(var obj in UnityEngine.Object.FindObjectsByType<Transform>())
                if(obj.name=="DuelEnemy") opponents++;
            if(opponents!=1 || arena.Hits<4 || arena.EnemyHp>=arena.enemyMaxHp) {
                Finish(1,$"Expected one rival hit by four bolts: rivals={opponents} hits={arena.Hits} hp={arena.EnemyHp}");return;
            }
            Finish(0,$"PASS: 1v1 duel, four bolts hit the rival (HP {arena.enemyMaxHp} -> {arena.EnemyHp}), UDP duplicate suppression");
        }
    }
    static void Finish(int code,string message) {
        SessionState.SetBool(Flag,false);
        EditorApplication.update-=Tick;
        Application.logMessageReceived-=Log;
        Debug.Log(message);
        // Exit disposes the play session and sockets.
        EditorApplication.Exit(code);
    }
}
#endif
