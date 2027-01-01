using System.IO;

namespace EasyHKMP.HybridCoop.Revive
{
    /// <summary>Wire discriminator for the downed player's state and the rescuer's responses.</summary>
    public enum ReviveEventType : byte
    {
        /// <summary>Announces an episode and its initial rescue requirement.</summary>
        EnteredDowned = 0,  // 빈사 진입
        /// <summary>Submits damage from a rescue attempt against the target episode.</summary>
        ReviveHit = 1,      // 동료의 유효 근접 대못 타격
        /// <summary>Closes the episode once the target's rescue is secured.</summary>
        Revived = 2,        // 부활 완료
        /// <summary>Directs the partner to end the encounter after both players fall.</summary>
        PartyWipe = 3,      // 2인 동시 빈사 -> 전멸 리셋
        /// <summary>Requests a reset of the accumulated down count at a rest point.</summary>
        ResetDownCount = 4, // 누적 다운 카운트 초기화
        /// <summary>Reports the target's remaining rescue requirement after a hit attempt.</summary>
        DownedProgress = 5,
        /// <summary>Mirrors a downed hero's movement cue on the other client.</summary>
        Wiggle = 6,         // 빈사/잠든 상태 꿈틀거림 신호
        /// <summary>Confirms the partner has applied the announced downed state.</summary>
        DownedAck = 7,      // 동료가 빈사 상태를 정상 수신·적용했음을 확인
        /// <summary>Reports that the announced episode cannot be applied in the current context.</summary>
        DownedReject = 8    // 동료가 규칙/씬 불일치로 빈사 패킷을 거절했음을 통지
    }

    /// <summary>Carries a rescue event, its episode identity and event-specific progress data.</summary>
    public struct ReviveStatePacket
    {
        /// <summary>Network ID of the hero whose downed state the event concerns.</summary>
        public ushort TargetPlayerId;
        /// <summary>Selects how the receiver interprets the progress fields.</summary>
        public ReviveEventType EventType;
        /// <summary>Encounter down count reported by the target, zero for the first awakening.</summary>
        public byte DownCount;
        /// <summary>Damage requested on a rescue hit, or damage still required in a progress report.</summary>
        public ushort RemainingHits;
        /// <summary>Distinguishes repeated downs of the same player, including in the same scene.</summary>
        public uint Episode;
        /// <summary>Scene name associated with the downed episode.</summary>
        public string Scene;
        /// <summary>Whether the payload includes a world position for the returning Soul effect.</summary>
        public bool HasShadePos;
        /// <summary>World X coordinate of the rescue strike when a position is supplied.</summary>
        public float ShadeX;
        /// <summary>World Y coordinate of the rescue strike when a position is supplied.</summary>
        public float ShadeY;

        /// <summary>Writes the rescue event in wire order, omitting coordinates when no position is supplied.</summary>
        public byte[] Serialize()
        {
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(TargetPlayerId);
                bw.Write((byte)EventType);
                bw.Write(DownCount);
                bw.Write(RemainingHits);
                bw.Write(Episode);
                bw.Write(Scene ?? string.Empty);
                bw.Write(HasShadePos);
                if (HasShadePos)
                {
                    bw.Write(ShadeX);
                    bw.Write(ShadeY);
                }
                return ms.ToArray();
            }
        }

        /// <summary>Reads a rescue event from its binary payload and defaults absent optional fields.</summary>
        public static ReviveStatePacket Deserialize(byte[] data)
        {
            using (var ms = new MemoryStream(data))
            using (var br = new BinaryReader(ms))
            {
                var p = new ReviveStatePacket
                {
                    TargetPlayerId = br.ReadUInt16(),
                    EventType = (ReviveEventType)br.ReadByte(),
                    DownCount = br.ReadByte(),
                    RemainingHits = br.ReadUInt16(),
                    Episode = br.ReadUInt32(),
                    Scene = br.ReadString()
                };
                if (ms.Position < ms.Length)
                {
                    p.HasShadePos = br.ReadBoolean();
                    if (p.HasShadePos && ms.Position + 8 <= ms.Length)
                    {
                        p.ShadeX = br.ReadSingle();
                        p.ShadeY = br.ReadSingle();
                    }
                }
                return p;
            }
        }
    }
}
