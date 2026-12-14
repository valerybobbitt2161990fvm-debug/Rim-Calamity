using System;
using System.Collections.Generic;
using LudeonTK;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RimCalamity
{
    /// 试验场专用的延时调度器
    /// 「预兆 → 降临」这类多拍子组合靠它一句话写完，不用为每次演示单独写 Comp
    /// 正式 boss 的技能节奏会走自己的实现，不依赖这里
    public class EffectLabSequencer : GameComponent
    {
        private struct Beat
        {
            public int tick;
            public Action action;
        }

        private readonly List<Beat> queue = new List<Beat>();

        // 必须正好是这个签名：Game.FillComponents 用 Activator.CreateInstance(type, new object[]{ game }) 建组件
        // 没有它会在加载存档时被吞成一行 "Could not instantiate a GameComponent"，之后所有组合拍子静默失效
        public EffectLabSequencer(Game game)
        {
        }

        public static void After(int delayTicks, Action action)
        {
            EffectLabSequencer seq = Current.Game?.GetComponent<EffectLabSequencer>();
            if (seq == null || action == null)
                return;

            seq.queue.Add(new Beat
            {
                tick = Find.TickManager.TicksGame + delayTicks,
                action = action
            });
        }

        public override void GameComponentTick()
        {
            if (queue.Count == 0)
                return;

            int now = Find.TickManager.TicksGame;
            for (int i = queue.Count - 1; i >= 0; i--)
            {
                if (queue[i].tick > now)
                    continue;

                Action action = queue[i].action;
                queue.RemoveAt(i);
                action();
            }
        }
    }
}
