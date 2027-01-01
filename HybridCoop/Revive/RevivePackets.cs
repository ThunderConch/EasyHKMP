using System.IO;

namespace EasyHKMP.HybridCoop.Revive
{
    public enum ReviveEventType : byte
    {
        EnteredDowned = 0,  // 빈사 진입
        ReviveHit = 1,      // 동료의 유효 근접 대못 타격
        Revived = 2,        // 부활 완료
        PartyWipe = 3,      // 2인 동시 빈사 -> 전멸 리셋
        ResetDownCount = 4, // 누적 다운 카운트 초기화
        DownedProgress = 5,
        Wiggle = 6,         // 빈사/잠든 상태 꿈틀거림 신호
        DownedAck = 7,      // 동료가 빈사 상태를 정상 수신·적용했음을 확인
        DownedReject = 8    // 동료가 규칙/씬 불일치로 빈사 패킷을 거절했음을 통지
    }

    public struct ReviveStatePacket
    {
        public ushort TargetPlayerId;
        public ReviveEventType EventType;
        public byte DownCount;
        public ushort RemainingHits;
        public uint Episode;
        public string Scene;
        public bool HasShadePos;
        public float ShadeX;
        public float ShadeY;
        public uint HitSeq;
        public byte AcceptedHits;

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
                bw.Write(HitSeq);
                bw.Write(AcceptedHits);
                return ms.ToArray();
            }
        }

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
                if (ms.Position + 4 <= ms.Length)
                {
                    p.HitSeq = br.ReadUInt32();
                }
                if (ms.Position < ms.Length) p.AcceptedHits = br.ReadByte();
                return p;
            }
        }
    }
}
