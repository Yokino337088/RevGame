using LightProto;
using System;
using MemoryPack;
using System.Collections.Generic;
using Fantasy;
using Fantasy.Pool;
using Fantasy.Network.Interface;
using Fantasy.Serialize;

#pragma warning disable CS8625 // Cannot convert null literal to non-nullable reference type.
#pragma warning disable CS8618
#pragma warning disable CS8601 // Possible null reference assignment in generated message copies.
// ReSharper disable InconsistentNaming
// ReSharper disable CollectionNeverUpdated.Global
// ReSharper disable RedundantTypeArgumentsOfMethod
// ReSharper disable PartialTypeWithSinglePart
// ReSharper disable UnusedAutoPropertyAccessor.Global
// ReSharper disable PreferConcreteValueOverDefault
// ReSharper disable RedundantNameQualifier
// ReSharper disable MemberCanBePrivate.Global
// ReSharper disable CheckNamespace
// ReSharper disable FieldCanBeMadeReadOnly.Global
// ReSharper disable RedundantUsingDirective
// ReSharper disable ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
namespace Fantasy
{
    /// <summary>
    /// 一条经 Battle 校验并排序的围棋操作。
    /// </summary>
    [Serializable]
    [ProtoContract]
    public partial class GoRelayCommand : AMessage, IDisposable
    {
        public static GoRelayCommand Create(bool autoReturn = true)
        {
            var goRelayCommand = MessageObjectPool<GoRelayCommand>.Rent();
            goRelayCommand.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                goRelayCommand.SetIsPool(false);
            }
            
            return goRelayCommand;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            Sequence = default;
            Side = default;
            Kind = default;
            X = default;
            Y = default;
            Payload = default;
            ElapsedMs = default;
            PreviousHash = default;
            ResultHash = default;
            MessageObjectPool<GoRelayCommand>.Return(this);
        }

        public void CopyTo(ref GoRelayCommand other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.Sequence = Sequence;
            other.Side = Side;
            other.Kind = Kind;
            other.X = X;
            other.Y = Y;
            other.Payload = Payload;
            other.ElapsedMs = ElapsedMs;
            other.PreviousHash = PreviousHash;
            other.ResultHash = ResultHash;

        }

        public GoRelayCommand DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        [ProtoMember(1)]
        public int Sequence { get; set; }
        [ProtoMember(2)]
        public int Side { get; set; }
        [ProtoMember(3)]
        public int Kind { get; set; }
        [ProtoMember(4)]
        public int X { get; set; }
        [ProtoMember(5)]
        public int Y { get; set; }
        [ProtoMember(6)]
        public string Payload { get; set; }
        [ProtoMember(7)]
        public long ElapsedMs { get; set; }
        [ProtoMember(8)]
        public string PreviousHash { get; set; }
        [ProtoMember(9)]
        public string ResultHash { get; set; }
    }
    /// <summary>
    /// 首次同步和重连携带完整操作序列，协商后普通操作可只带最新一手。
    /// </summary>
    [Serializable]
    [ProtoContract]
    public partial class GoRelayState : AMessage, IDisposable
    {
        public static GoRelayState Create(bool autoReturn = true)
        {
            var goRelayState = MessageObjectPool<GoRelayState>.Rent();
            goRelayState.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                goRelayState.SetIsPool(false);
            }
            
            return goRelayState;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            RoomId = default;
            Phase = default;
            MySide = default;
            BlackName = default;
            WhiteName = default;
            CoreVersion = default;
            RulesJson = default;
            foreach (var __t in Commands) __t.Dispose();
            Commands.Clear();
            StartUtcMs = default;
            ServerUtcMs = default;
            ReconnectDeadlineUtcMs = default;
            Reason = default;
            MatchKind = default;
            BaseSequence = default;
            RatingFinalized = default;
            RatingDelta = default;
            DuelId = default;
            DuelAvailable = default;
            MessageObjectPool<GoRelayState>.Return(this);
        }

        public void CopyTo(ref GoRelayState other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.RoomId = RoomId;
            other.Phase = Phase;
            other.MySide = MySide;
            other.BlackName = BlackName;
            other.WhiteName = WhiteName;
            other.CoreVersion = CoreVersion;
            other.RulesJson = RulesJson;
            other.Commands = new List<GoRelayCommand>(Commands.Count);
            foreach (var __item in Commands) other.Commands.Add(__item.DeepCopy());
            other.StartUtcMs = StartUtcMs;
            other.ServerUtcMs = ServerUtcMs;
            other.ReconnectDeadlineUtcMs = ReconnectDeadlineUtcMs;
            other.Reason = Reason;
            other.MatchKind = MatchKind;
            other.BaseSequence = BaseSequence;
            other.RatingFinalized = RatingFinalized;
            other.RatingDelta = RatingDelta;
            other.DuelId = DuelId;
            other.DuelAvailable = DuelAvailable;

        }

        public GoRelayState DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        [ProtoMember(1)]
        public string RoomId { get; set; }
        [ProtoMember(2)]
        public string Phase { get; set; }
        [ProtoMember(3)]
        public int MySide { get; set; }
        [ProtoMember(4)]
        public string BlackName { get; set; }
        [ProtoMember(5)]
        public string WhiteName { get; set; }
        [ProtoMember(6)]
        public string CoreVersion { get; set; }
        [ProtoMember(7)]
        public string RulesJson { get; set; }
        [ProtoMember(8)]
        public List<GoRelayCommand> Commands { get; set; } = new List<GoRelayCommand>();
        [ProtoMember(9)]
        public long StartUtcMs { get; set; }
        [ProtoMember(10)]
        public long ServerUtcMs { get; set; }
        [ProtoMember(11)]
        public long ReconnectDeadlineUtcMs { get; set; }
        [ProtoMember(12)]
        public string Reason { get; set; }
        [ProtoMember(13)]
        public string MatchKind { get; set; }
        [ProtoMember(14)]
        public int BaseSequence { get; set; }
        [ProtoMember(15)]
        public bool RatingFinalized { get; set; }
        [ProtoMember(16)]
        public int RatingDelta { get; set; }
        [ProtoMember(17)]
        public string DuelId { get; set; }
        [ProtoMember(18)]
        public bool DuelAvailable { get; set; }
    }
    /// <summary>
    /// 匿名身份只用于本次休闲联机；恢复令牌不可作为日志或公开昵称。
    /// </summary>
    [Serializable]
    [ProtoContract]
    public partial class C2G_GoHelloRequest : AMessage, IRequest
    {
        public static C2G_GoHelloRequest Create(bool autoReturn = true)
        {
            var c2G_GoHelloRequest = MessageObjectPool<C2G_GoHelloRequest>.Rent();
            c2G_GoHelloRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_GoHelloRequest.SetIsPool(false);
            }
            
            return c2G_GoHelloRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            CoreVersion = default;
            Nickname = default;
            ResumeToken = default;
            RulesJson = default;
            MatchKind = default;
            SupportsDelta = default;
            DuelFingerprint = default;
            MessageObjectPool<C2G_GoHelloRequest>.Return(this);
        }

        public void CopyTo(ref C2G_GoHelloRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.CoreVersion = CoreVersion;
            other.Nickname = Nickname;
            other.ResumeToken = ResumeToken;
            other.RulesJson = RulesJson;
            other.MatchKind = MatchKind;
            other.SupportsDelta = SupportsDelta;
            other.DuelFingerprint = DuelFingerprint;

        }

        public C2G_GoHelloRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_GoHelloRequest; } 
        [ProtoIgnore]
        public G2C_GoHelloResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public string CoreVersion { get; set; }
        [ProtoMember(2)]
        public string Nickname { get; set; }
        [ProtoMember(3)]
        public string ResumeToken { get; set; }
        [ProtoMember(4)]
        public string RulesJson { get; set; }
        [ProtoMember(5)]
        public string MatchKind { get; set; }
        [ProtoMember(6)]
        public bool SupportsDelta { get; set; }
        [ProtoMember(7)]
        public int DuelFingerprint { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_GoHelloResponse : AMessage, IResponse
    {
        public static G2C_GoHelloResponse Create(bool autoReturn = true)
        {
            var g2C_GoHelloResponse = MessageObjectPool<G2C_GoHelloResponse>.Rent();
            g2C_GoHelloResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_GoHelloResponse.SetIsPool(false);
            }
            
            return g2C_GoHelloResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            Token = default;
            if (State != null)
            {
                State.Dispose();
                State = null;
            }
            Reason = default;
            MessageObjectPool<G2C_GoHelloResponse>.Return(this);
        }

        public void CopyTo(ref G2C_GoHelloResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.Token = Token;
            other.State = State?.DeepCopy();
            other.Reason = Reason;

        }

        public G2C_GoHelloResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_GoHelloResponse; } 
        [ProtoMember(4)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public string Token { get; set; }
        [ProtoMember(2)]
        public GoRelayState State { get; set; }
        [ProtoMember(3)]
        public string Reason { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2G_GoMatchRequest : AMessage, IRequest
    {
        public static C2G_GoMatchRequest Create(bool autoReturn = true)
        {
            var c2G_GoMatchRequest = MessageObjectPool<C2G_GoMatchRequest>.Rent();
            c2G_GoMatchRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_GoMatchRequest.SetIsPool(false);
            }
            
            return c2G_GoMatchRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            Cancel = default;
            LocalRating = default;
            MessageObjectPool<C2G_GoMatchRequest>.Return(this);
        }

        public void CopyTo(ref C2G_GoMatchRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.Cancel = Cancel;
            other.LocalRating = LocalRating;

        }

        public C2G_GoMatchRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_GoMatchRequest; } 
        [ProtoIgnore]
        public G2C_GoMatchResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public bool Cancel { get; set; }
        [ProtoMember(2)]
        public int LocalRating { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_GoMatchResponse : AMessage, IResponse
    {
        public static G2C_GoMatchResponse Create(bool autoReturn = true)
        {
            var g2C_GoMatchResponse = MessageObjectPool<G2C_GoMatchResponse>.Rent();
            g2C_GoMatchResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_GoMatchResponse.SetIsPool(false);
            }
            
            return g2C_GoMatchResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            if (State != null)
            {
                State.Dispose();
                State = null;
            }
            Reason = default;
            MessageObjectPool<G2C_GoMatchResponse>.Return(this);
        }

        public void CopyTo(ref G2C_GoMatchResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.State = State?.DeepCopy();
            other.Reason = Reason;

        }

        public G2C_GoMatchResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_GoMatchResponse; } 
        [ProtoMember(3)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public GoRelayState State { get; set; }
        [ProtoMember(2)]
        public string Reason { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2G_GoCommandRequest : AMessage, IRequest
    {
        public static C2G_GoCommandRequest Create(bool autoReturn = true)
        {
            var c2G_GoCommandRequest = MessageObjectPool<C2G_GoCommandRequest>.Rent();
            c2G_GoCommandRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_GoCommandRequest.SetIsPool(false);
            }
            
            return c2G_GoCommandRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            RoomId = default;
            if (Command != null)
            {
                Command.Dispose();
                Command = null;
            }
            MessageObjectPool<C2G_GoCommandRequest>.Return(this);
        }

        public void CopyTo(ref C2G_GoCommandRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.RoomId = RoomId;
            other.Command = Command?.DeepCopy();

        }

        public C2G_GoCommandRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_GoCommandRequest; } 
        [ProtoIgnore]
        public G2C_GoCommandResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public string RoomId { get; set; }
        [ProtoMember(2)]
        public GoRelayCommand Command { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_GoCommandResponse : AMessage, IResponse
    {
        public static G2C_GoCommandResponse Create(bool autoReturn = true)
        {
            var g2C_GoCommandResponse = MessageObjectPool<G2C_GoCommandResponse>.Rent();
            g2C_GoCommandResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_GoCommandResponse.SetIsPool(false);
            }
            
            return g2C_GoCommandResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            if (State != null)
            {
                State.Dispose();
                State = null;
            }
            Reason = default;
            MessageObjectPool<G2C_GoCommandResponse>.Return(this);
        }

        public void CopyTo(ref G2C_GoCommandResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.State = State?.DeepCopy();
            other.Reason = Reason;

        }

        public G2C_GoCommandResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_GoCommandResponse; } 
        [ProtoMember(3)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public GoRelayState State { get; set; }
        [ProtoMember(2)]
        public string Reason { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2G_GoSyncRequest : AMessage, IRequest
    {
        public static C2G_GoSyncRequest Create(bool autoReturn = true)
        {
            var c2G_GoSyncRequest = MessageObjectPool<C2G_GoSyncRequest>.Rent();
            c2G_GoSyncRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_GoSyncRequest.SetIsPool(false);
            }
            
            return c2G_GoSyncRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            MessageObjectPool<C2G_GoSyncRequest>.Return(this);
        }

        public void CopyTo(ref C2G_GoSyncRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }

        }

        public C2G_GoSyncRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_GoSyncRequest; } 
        [ProtoIgnore]
        public G2C_GoSyncResponse ResponseType { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_GoSyncResponse : AMessage, IResponse
    {
        public static G2C_GoSyncResponse Create(bool autoReturn = true)
        {
            var g2C_GoSyncResponse = MessageObjectPool<G2C_GoSyncResponse>.Rent();
            g2C_GoSyncResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_GoSyncResponse.SetIsPool(false);
            }
            
            return g2C_GoSyncResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            if (State != null)
            {
                State.Dispose();
                State = null;
            }
            Reason = default;
            MessageObjectPool<G2C_GoSyncResponse>.Return(this);
        }

        public void CopyTo(ref G2C_GoSyncResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.State = State?.DeepCopy();
            other.Reason = Reason;

        }

        public G2C_GoSyncResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_GoSyncResponse; } 
        [ProtoMember(3)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public GoRelayState State { get; set; }
        [ProtoMember(2)]
        public string Reason { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2G_GoLeaveRequest : AMessage, IRequest
    {
        public static C2G_GoLeaveRequest Create(bool autoReturn = true)
        {
            var c2G_GoLeaveRequest = MessageObjectPool<C2G_GoLeaveRequest>.Rent();
            c2G_GoLeaveRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_GoLeaveRequest.SetIsPool(false);
            }
            
            return c2G_GoLeaveRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            MessageObjectPool<C2G_GoLeaveRequest>.Return(this);
        }

        public void CopyTo(ref C2G_GoLeaveRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }

        }

        public C2G_GoLeaveRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_GoLeaveRequest; } 
        [ProtoIgnore]
        public G2C_GoLeaveResponse ResponseType { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_GoLeaveResponse : AMessage, IResponse
    {
        public static G2C_GoLeaveResponse Create(bool autoReturn = true)
        {
            var g2C_GoLeaveResponse = MessageObjectPool<G2C_GoLeaveResponse>.Rent();
            g2C_GoLeaveResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_GoLeaveResponse.SetIsPool(false);
            }
            
            return g2C_GoLeaveResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            if (State != null)
            {
                State.Dispose();
                State = null;
            }
            Reason = default;
            MessageObjectPool<G2C_GoLeaveResponse>.Return(this);
        }

        public void CopyTo(ref G2C_GoLeaveResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.State = State?.DeepCopy();
            other.Reason = Reason;

        }

        public G2C_GoLeaveResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_GoLeaveResponse; } 
        [ProtoMember(3)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public GoRelayState State { get; set; }
        [ProtoMember(2)]
        public string Reason { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2G_GoHeartbeatRequest : AMessage, IRequest
    {
        public static C2G_GoHeartbeatRequest Create(bool autoReturn = true)
        {
            var c2G_GoHeartbeatRequest = MessageObjectPool<C2G_GoHeartbeatRequest>.Rent();
            c2G_GoHeartbeatRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_GoHeartbeatRequest.SetIsPool(false);
            }
            
            return c2G_GoHeartbeatRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            MessageObjectPool<C2G_GoHeartbeatRequest>.Return(this);
        }

        public void CopyTo(ref C2G_GoHeartbeatRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }

        }

        public C2G_GoHeartbeatRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_GoHeartbeatRequest; } 
        [ProtoIgnore]
        public G2C_GoHeartbeatResponse ResponseType { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_GoHeartbeatResponse : AMessage, IResponse
    {
        public static G2C_GoHeartbeatResponse Create(bool autoReturn = true)
        {
            var g2C_GoHeartbeatResponse = MessageObjectPool<G2C_GoHeartbeatResponse>.Rent();
            g2C_GoHeartbeatResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_GoHeartbeatResponse.SetIsPool(false);
            }
            
            return g2C_GoHeartbeatResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            ServerUtcMs = default;
            Reason = default;
            MessageObjectPool<G2C_GoHeartbeatResponse>.Return(this);
        }

        public void CopyTo(ref G2C_GoHeartbeatResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.ServerUtcMs = ServerUtcMs;
            other.Reason = Reason;

        }

        public G2C_GoHeartbeatResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_GoHeartbeatResponse; } 
        [ProtoMember(3)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public long ServerUtcMs { get; set; }
        [ProtoMember(2)]
        public string Reason { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_GoState : AMessage, IMessage
    {
        public static G2C_GoState Create(bool autoReturn = true)
        {
            var g2C_GoState = MessageObjectPool<G2C_GoState>.Rent();
            g2C_GoState.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_GoState.SetIsPool(false);
            }
            
            return g2C_GoState;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            if (State != null)
            {
                State.Dispose();
                State = null;
            }
            MessageObjectPool<G2C_GoState>.Return(this);
        }

        public void CopyTo(ref G2C_GoState other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.State = State?.DeepCopy();

        }

        public G2C_GoState DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_GoState; } 
        [ProtoMember(1)]
        public GoRelayState State { get; set; }
    }
    /// <summary>
    /// 原围棋房间内的决斗请求。就绪、输入序号和补帧游标各自独立。
    /// </summary>
    [Serializable]
    [ProtoContract]
    public partial class C2G_GoDuelRequest : AMessage, IRequest
    {
        public static C2G_GoDuelRequest Create(bool autoReturn = true)
        {
            var c2G_GoDuelRequest = MessageObjectPool<C2G_GoDuelRequest>.Rent();
            c2G_GoDuelRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_GoDuelRequest.SetIsPool(false);
            }
            
            return c2G_GoDuelRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            RoomId = default;
            Operation = default;
            Fingerprint = default;
            AfterFrame = default;
            InputFrame = default;
            Input = default;
            HashFrame = default;
            Hash = default;
            MotionStamp = default;
            ButtonsA = default;
            ButtonsB = default;
            PushHealthy = default;
            MessageObjectPool<C2G_GoDuelRequest>.Return(this);
        }

        public void CopyTo(ref C2G_GoDuelRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.RoomId = RoomId;
            other.Operation = Operation;
            other.Fingerprint = Fingerprint;
            other.AfterFrame = AfterFrame;
            other.InputFrame = InputFrame;
            other.Input = Input;
            other.HashFrame = HashFrame;
            other.Hash = Hash;
            other.MotionStamp = MotionStamp;
            other.ButtonsA = ButtonsA;
            other.ButtonsB = ButtonsB;
            other.PushHealthy = PushHealthy;

        }

        public C2G_GoDuelRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_GoDuelRequest; } 
        [ProtoIgnore]
        public G2C_GoDuelResponse ResponseType { get; set; }
        /// <summary>
        /// 原围棋房间号，用来避免迟到的请求串进新房间。
        /// </summary>
        [ProtoMember(1)]
        public string RoomId { get; set; }
        /// <summary>
        /// 0 读历史、1 发起、2 场景就绪、3 提交意图、4 开发发起；5 至 9 为选角与加载。
        /// </summary>
        [ProtoMember(2)]
        public int Operation { get; set; }
        /// <summary>
        /// 决斗网络版本与规则的联合指纹，房间在接纳命令前校验。
        /// </summary>
        [ProtoMember(3)]
        public int Fingerprint { get; set; }
        /// <summary>
        /// 调用方最后已消费的连续帧，0 表示从开局起拉取。
        /// </summary>
        [ProtoMember(4)]
        public int AfterFrame { get; set; }
        /// <summary>
        /// 保留原字段编号。Input 操作使用，表示本席本次连接内的单调输入序号。
        /// </summary>
        [ProtoMember(5)]
        public int InputFrame { get; set; }
        /// <summary>
        /// 战斗时是六位意图；准备时 6/7 携带角色编号，8 携带 0 至 100 的加载进度。座位由 Session 决定。
        /// </summary>
        [ProtoMember(6)]
        public int Input { get; set; }
        /// <summary>
        /// 这次上报的是已执行的抽样帧。0 表示不携带对账样本。
        /// </summary>
        [ProtoMember(7)]
        public int HashFrame { get; set; }
        /// <summary>
        /// 同一逻辑帧的本地指纹。指纹本身允许为 0，以 HashFrame 判断是否上报。
        /// </summary>
        [ProtoMember(8)]
        public int Hash { get; set; }
        /// <summary>
        /// 高位为方向采样序号，低两位为方向。
        /// </summary>
        [ProtoMember(9)]
        public int MotionStamp { get; set; }
        /// <summary>
        /// 两组各八个按钮字，高位结束标记保留空队列。
        /// </summary>
        [ProtoMember(10)]
        public long ButtonsA { get; set; }
        [ProtoMember(11)]
        public long ButtonsB { get; set; }
        /// <summary>
        /// 近期持续收到完整推送时，允许普通输入不带重复历史。
        /// </summary>
        [ProtoMember(12)]
        public bool PushHealthy { get; set; }
    }
    /// <summary>
    /// 权威决斗的连续帧响应。封帧回执仅归本次请求的认证席位。
    /// </summary>
    [Serializable]
    [ProtoContract]
    public partial class G2C_GoDuelResponse : AMessage, IResponse
    {
        public static G2C_GoDuelResponse Create(bool autoReturn = true)
        {
            var g2C_GoDuelResponse = MessageObjectPool<G2C_GoDuelResponse>.Rent();
            g2C_GoDuelResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_GoDuelResponse.SetIsPool(false);
            }
            
            return g2C_GoDuelResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            DuelId = default;
            Reason = default;
            ReadyMask = default;
            AfterFrame = default;
            Frames.Clear();
            Result = default;
            FinalHash = default;
            ErrorCode = default;
            HashAckFrame = default;
            HashMatchedFrame = default;
            HashMismatchFrame = default;
            InputAckFrame = default;
            InputAckSequence = default;
            PendingActionSequence = default;
            PendingActionUntil = default;
            PrepRevision = default;
            PrepPhase = default;
            BlackRole = default;
            WhiteRole = default;
            PrepLocked = default;
            BlackLoad = default;
            WhiteLoad = default;
            PrepRemainingMs = default;
            RealtimeGrant = default;
            MessageObjectPool<G2C_GoDuelResponse>.Return(this);
        }

        public void CopyTo(ref G2C_GoDuelResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.DuelId = DuelId;
            other.Reason = Reason;
            other.ReadyMask = ReadyMask;
            other.AfterFrame = AfterFrame;
            other.Frames = new List<int>(Frames);
            other.Result = Result;
            other.FinalHash = FinalHash;
            other.ErrorCode = ErrorCode;
            other.HashAckFrame = HashAckFrame;
            other.HashMatchedFrame = HashMatchedFrame;
            other.HashMismatchFrame = HashMismatchFrame;
            other.InputAckFrame = InputAckFrame;
            other.InputAckSequence = InputAckSequence;
            other.PendingActionSequence = PendingActionSequence;
            other.PendingActionUntil = PendingActionUntil;
            other.PrepRevision = PrepRevision;
            other.PrepPhase = PrepPhase;
            other.BlackRole = BlackRole;
            other.WhiteRole = WhiteRole;
            other.PrepLocked = PrepLocked;
            other.BlackLoad = BlackLoad;
            other.WhiteLoad = WhiteLoad;
            other.PrepRemainingMs = PrepRemainingMs;
            other.RealtimeGrant = RealtimeGrant;

        }

        public G2C_GoDuelResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_GoDuelResponse; } 
        /// <summary>
        /// 权威方发出的决斗标识，用来过滤旧局回复。
        /// </summary>
        [ProtoMember(1)]
        public string DuelId { get; set; }
        /// <summary>
        /// 失败原因；成功时可为空。
        /// </summary>
        [ProtoMember(2)]
        public string Reason { get; set; }
        /// <summary>
        /// 低两位对应黑白就绪，场景完成后才置位。
        /// </summary>
        [ProtoMember(3)]
        public int ReadyMask { get; set; }
        /// <summary>
        /// 本包历史的起算游标，第一条命令属于此值加一的帧。
        /// </summary>
        [ProtoMember(4)]
        public int AfterFrame { get; set; }
        /// <summary>
        /// 从回复 AfterFrame 加一开始的连续帧，每个整数打包两席。
        /// </summary>
        [ProtoMember(5)]
        public List<int> Frames { get; set; } = new List<int>();
        /// <summary>
        /// 权威端最新快照的胜负码。
        /// </summary>
        [ProtoMember(6)]
        public int Result { get; set; }
        /// <summary>
        /// 终局帧的权威指纹，只能与相同帧号比较。
        /// </summary>
        [ProtoMember(7)]
        public int FinalHash { get; set; }
        /// <summary>
        /// 保留 Fantasy 在旧版隐式生成的错误码编号，避免扩展后旧版把确认帧读成错误码。
        /// </summary>
        [ProtoMember(8)]
        public uint ErrorCode { get; set; }
        /// <summary>
        /// 本次成功确认的样本帧号。客户端据此停止重发该样本。
        /// </summary>
        [ProtoMember(9)]
        public int HashAckFrame { get; set; }
        /// <summary>
        /// 两席均确认一致的最新样本帧号。0 表示本包没有公告。
        /// </summary>
        [ProtoMember(10)]
        public int HashMatchedFrame { get; set; }
        /// <summary>
        /// 本房间首次发现分歧时的样本帧号。0 表示尚未发现分歧。
        /// </summary>
        [ProtoMember(11)]
        public int HashMismatchFrame { get; set; }
        /// <summary>
        /// 以下输入回执对应的已封口帧。0 表示本包没有追到权威上界，不能清理输入日志。
        /// </summary>
        [ProtoMember(12)]
        public int InputAckFrame { get; set; }
        /// <summary>
        /// 权威封到回执帧时已处理的本席输入序号。未封口请求不会提前确认。
        /// </summary>
        [ProtoMember(13)]
        public int InputAckSequence { get; set; }
        /// <summary>
        /// 已接收但仍在等恢复期的招式序号。客户端仅对该序号保留待执行招式。
        /// </summary>
        [ProtoMember(14)]
        public int PendingActionSequence { get; set; }
        /// <summary>
        /// 待执行招式的最后有效权威帧。重演必须沿用此到期帧。
        /// </summary>
        [ProtoMember(15)]
        public int PendingActionUntil { get; set; }
        /// <summary>
        /// 准备快照版本；0 表示正式战斗回包不再附带准备状态。
        /// </summary>
        [ProtoMember(16)]
        public int PrepRevision { get; set; }
        /// <summary>
        /// 准备阶段：等待、选角、加载、放行、取消。
        /// </summary>
        [ProtoMember(17)]
        public int PrepPhase { get; set; }
        /// <summary>
        /// 黑方和白方独立选择的角色，1 绯焰、2 鸦鸦。
        /// </summary>
        [ProtoMember(18)]
        public int BlackRole { get; set; }
        [ProtoMember(19)]
        public int WhiteRole { get; set; }
        /// <summary>
        /// 低两位是双方锁角标志。
        /// </summary>
        [ProtoMember(20)]
        public int PrepLocked { get; set; }
        /// <summary>
        /// 各端真实预加载进度，范围 0 到 100。
        /// </summary>
        [ProtoMember(21)]
        public int BlackLoad { get; set; }
        [ProtoMember(22)]
        public int WhiteLoad { get; set; }
        /// <summary>
        /// 权威选角剩余时间，单位毫秒。
        /// </summary>
        [ProtoMember(23)]
        public int PrepRemainingMs { get; set; }
        /// <summary>
        /// 仅在已认证主连接就绪时下发的短期实时通道授权。
        /// </summary>
        [ProtoMember(24)]
        public string RealtimeGrant { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_DuelPush : AMessage, IMessage
    {
        public static G2C_DuelPush Create(bool autoReturn = true)
        {
            var g2C_DuelPush = MessageObjectPool<G2C_DuelPush>.Rent();
            g2C_DuelPush.AutoReturn = autoReturn;

            if (!autoReturn)
            {
                g2C_DuelPush.SetIsPool(false);
            }

            return g2C_DuelPush;
        }

        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool())
            {
                return;
            }
            if (State != null)
            {
                State.Dispose();
                State = null;
            }
            SealGapMs = default;
            DiskLag = default;
            Received = default;
            MotionStamp = default;
            MotionFrame = default;
            CommitMs = default;
            MessageObjectPool<G2C_DuelPush>.Return(this);
        }

        public void CopyTo(ref G2C_DuelPush other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.State = State?.DeepCopy();
            other.SealGapMs = SealGapMs;
            other.DiskLag = DiskLag;
            other.Received = Received;
            other.MotionStamp = MotionStamp;
            other.MotionFrame = MotionFrame;
            other.CommitMs = CommitMs;

        }

        public G2C_DuelPush DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_DuelPush; }
        [ProtoMember(1)]
        public G2C_GoDuelResponse State { get; set; }
        [ProtoMember(2)]
        public int SealGapMs { get; set; }
        [ProtoMember(3)]
        public int DiskLag { get; set; }
        /// <summary>
        /// 已持久化的接收上界。只允许停止冗余，不能裁剪预测。
        /// </summary>
        [ProtoMember(4)]
        public int Received { get; set; }
        /// <summary>
        /// 本席当前方向与采样序号，离线换代后从零开始。
        /// </summary>
        [ProtoMember(5)]
        public int MotionStamp { get; set; }
        /// <summary>
        /// 该方向首次可进入的权威帧。
        /// </summary>
        [ProtoMember(6)]
        public int MotionFrame { get; set; }
        /// <summary>
        /// 日志版本就绪前等待的单调毫秒。
        /// </summary>
        [ProtoMember(7)]
        public int CommitMs { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2G_DuelStream : AMessage, IMessage
    {
        public static C2G_DuelStream Create(bool autoReturn = true)
        {
            var c2G_DuelStream = MessageObjectPool<C2G_DuelStream>.Rent();
            c2G_DuelStream.AutoReturn = autoReturn;

            if (!autoReturn)
            {
                c2G_DuelStream.SetIsPool(false);
            }

            return c2G_DuelStream;
        }

        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool())
            {
                return;
            }
            Data = null;
            MessageObjectPool<C2G_DuelStream>.Return(this);
        }

        public void CopyTo(ref C2G_DuelStream other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.Data = Data?.Clone() as byte[];

        }

        public C2G_DuelStream DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_DuelStream; }
        /// <summary>
        /// 第二条 KCP 只承载与 UDP 相同的签名战斗帧。
        /// </summary>
        [ProtoMember(1)]
        public byte[] Data { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_DuelStream : AMessage, IMessage
    {
        public static G2C_DuelStream Create(bool autoReturn = true)
        {
            var g2C_DuelStream = MessageObjectPool<G2C_DuelStream>.Rent();
            g2C_DuelStream.AutoReturn = autoReturn;

            if (!autoReturn)
            {
                g2C_DuelStream.SetIsPool(false);
            }

            return g2C_DuelStream;
        }

        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool())
            {
                return;
            }
            Data = null;
            MessageObjectPool<G2C_DuelStream>.Return(this);
        }

        public void CopyTo(ref G2C_DuelStream other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.Data = Data?.Clone() as byte[];

        }

        public G2C_DuelStream DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_DuelStream; }
        /// <summary>
        /// 只传输过认证的窗口批次。
        /// </summary>
        [ProtoMember(1)]
        public byte[] Data { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2G_TestMessage : AMessage, IMessage
    {
        public static C2G_TestMessage Create(bool autoReturn = true)
        {
            var c2G_TestMessage = MessageObjectPool<C2G_TestMessage>.Rent();
            c2G_TestMessage.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_TestMessage.SetIsPool(false);
            }
            
            return c2G_TestMessage;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            Tag = default;
            MessageObjectPool<C2G_TestMessage>.Return(this);
        }

        public void CopyTo(ref C2G_TestMessage other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.Tag = Tag;

        }

        public C2G_TestMessage DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_TestMessage; } 
        [ProtoMember(1)]
        public string Tag { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2G_TestRequest : AMessage, IRequest
    {
        public static C2G_TestRequest Create(bool autoReturn = true)
        {
            var c2G_TestRequest = MessageObjectPool<C2G_TestRequest>.Rent();
            c2G_TestRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_TestRequest.SetIsPool(false);
            }
            
            return c2G_TestRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            Tag = default;
            MessageObjectPool<C2G_TestRequest>.Return(this);
        }

        public void CopyTo(ref C2G_TestRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.Tag = Tag;

        }

        public C2G_TestRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_TestRequest; } 
        [ProtoIgnore]
        public G2C_TestResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public string Tag { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_TestResponse : AMessage, IResponse
    {
        public static G2C_TestResponse Create(bool autoReturn = true)
        {
            var g2C_TestResponse = MessageObjectPool<G2C_TestResponse>.Rent();
            g2C_TestResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_TestResponse.SetIsPool(false);
            }
            
            return g2C_TestResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            Tag = default;
            MessageObjectPool<G2C_TestResponse>.Return(this);
        }

        public void CopyTo(ref G2C_TestResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.Tag = Tag;

        }

        public G2C_TestResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_TestResponse; } 
        [ProtoMember(2)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public string Tag { get; set; }
    }
}