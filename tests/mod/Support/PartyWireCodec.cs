using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Web.Script.Serialization;
using MAI2.Memory;
using Manager.Party.Party;
using PartyLink;

namespace WorldLinkBots
{
    public sealed class PartyWirePacket
    {
        public Command Command { get; private set; }
        public ICommandParam Payload { get; private set; }
        // Binary messages retain their zero padding, matching Packet.getParam.
        public byte[] RawPayload { get; private set; }

        internal PartyWirePacket(Command command, ICommandParam payload, byte[] rawPayload)
        {
            Command = command;
            Payload = payload;
            RawPayload = rawPayload;
        }
    }

    // Adapter for the already-installed WorldLink plaintext PartyLink transport.
    // This test client uses the game's binary serializers but never calls JsonUtility,
    // game logging, native sockets, or Unity lifecycle methods.
    public static class PartyWireCodec
    {
        public const int MaxPacketSize = WorldLink.FourMachineProtocol.PacketCapacity;
        public const uint WireVersion = WorldLink.FourMachineProtocol.WireVersion;
        private static readonly object InitializeLock = new object();
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly Dictionary<System.Type, FieldInfo[]> FieldCache = new Dictionary<System.Type, FieldInfo[]>();
        private static bool initialized;

        public static void Initialize()
        {
            lock (InitializeLock)
            {
                if (initialized) return;
                WorldLink.FourMachineProtocol.Initialize();
                initialized = true;
            }
        }

        public static byte[] Encode(ICommandParam payload)
        {
            if (payload == null) throw new ArgumentNullException("payload");
            Initialize();
            Command command = payload.getCommand();
            System.Type expected = CommandType(command);
            if (payload.GetType() != expected)
                throw new InvalidDataException("Wrong payload type for command " + (int)command + ".");
            byte[] raw;
            if (IsBinary(command))
            {
                raw = new byte[MaxPacketSize];
                var chunk = new Chunk(0, raw.Length, raw);
                int size;
                switch (command)
                {
                    case Command.ClientPlayInfo: size = ((ClientPlayInfo)payload).Serialize(0, chunk); break;
                    case Command.PartyPlayInfo: size = ((PartyPlayInfo)payload).Serialize(0, chunk); break;
                    case Command.PartyMemberInfo: size = ((PartyMemberInfo)payload).Serialize(0, chunk); break;
                    case Command.SettingHostAddress: size = ((Setting.SettingHostAddress)payload).serialize(0, chunk); break;
                    case Command.AdvocateDelivery: size = ((AdvocateDelivery)payload).serialize(0, chunk); break;
                    default: throw new InvalidDataException("Unsupported binary command.");
                }
                Array.Resize(ref raw, size);
            }
            else raw = Utf8.GetBytes(ToJson(payload));

            // Packet.encode pads everything after the length word to an AES block,
            // even though WorldLink's encrypt prefix copies the packet unchanged.
            int packetSize = checked(4 + ((12 + raw.Length + 15) & ~15));
            ValidateLength(packetSize);
            byte[] result = new byte[packetSize];
            WriteUInt32(result, 0, (uint)packetSize);
            WriteUInt32(result, 4, WireVersion);
            WriteUInt32(result, 8, WireVersion);
            WriteUInt32(result, 12, (uint)command);
            Buffer.BlockCopy(raw, 0, result, 16, raw.Length);
            return result;
        }

        public static PartyWirePacket Decode(byte[] packet)
        {
            if (packet == null) throw new ArgumentNullException("packet");
            Initialize();
            ValidateLength(packet.Length);
            if (ReadUInt32(packet, 0) != packet.Length)
                throw new InvalidDataException("Packet length does not match its frame.");
            if (ReadUInt32(packet, 4) != WireVersion || ReadUInt32(packet, 8) != WireVersion)
                throw new InvalidDataException("Room uses a different WorldLink wire version.");
            Command command = (Command)ReadUInt32(packet, 12);
            System.Type type = CommandType(command);
            byte[] raw = new byte[packet.Length - 16];
            Buffer.BlockCopy(packet, 16, raw, 0, raw.Length);
            ICommandParam payload;
            try
            {
                if (IsBinary(command))
                {
                    int position = 0;
                    var chunk = new Chunk(0, raw.Length, raw);
                    switch (command)
                    {
                        case Command.ClientPlayInfo: payload = new ClientPlayInfo().Deserialize(ref position, chunk); break;
                        case Command.PartyPlayInfo: payload = new PartyPlayInfo().Deserialize(ref position, chunk); break;
                        case Command.PartyMemberInfo: payload = new PartyMemberInfo().Deserialize(ref position, chunk); break;
                        case Command.SettingHostAddress: payload = new Setting.SettingHostAddress().deserialize(ref position, chunk); break;
                        case Command.AdvocateDelivery: payload = new AdvocateDelivery().deserialize(ref position, chunk); break;
                        default: throw new InvalidDataException("Unsupported binary command.");
                    }
                    ValidatePadding(raw, position);
                }
                else
                {
                    int count = raw.Length;
                    while (count > 0 && raw[count - 1] == 0) count--;
                    ValidatePadding(raw, count);
                    payload = (ICommandParam)FromJson(Utf8.GetString(raw, 0, count), type);
                    if (payload == null) throw new InvalidDataException("Null command payload.");
                }
            }
            catch (Exception error)
            {
                if (error is InvalidDataException) throw;
                throw new InvalidDataException("Invalid payload for command " + (int)command + ".", error);
            }
            return new PartyWirePacket(command, payload, raw);
        }

        public static string ToJson(object value)
        {
            return NewJson().Serialize(ToJsonValue(value, 0));
        }

        public static T FromJson<T>(string json)
        {
            return (T)FromJson(json, typeof(T));
        }

        public static object FromJson(string json, System.Type type)
        {
            if (json == null) throw new ArgumentNullException("json");
            if (type == null) throw new ArgumentNullException("type");
            return FromJsonValue(NewJson().DeserializeObject(json), type, 0);
        }

        private static JavaScriptSerializer NewJson()
        {
            return new JavaScriptSerializer { MaxJsonLength = 1024 * 1024, RecursionLimit = 64 };
        }

        private static object ToJsonValue(object value, int depth)
        {
            if (depth > 32) throw new InvalidDataException("JSON nesting is too deep.");
            if (value == null) return null;
            System.Type type = value.GetType();
            if (type.IsEnum) return Convert.ChangeType(value, Enum.GetUnderlyingType(type), CultureInfo.InvariantCulture);
            if (type == typeof(string) || type.IsPrimitive || type == typeof(decimal)) return value;
            IDictionary dictionary = value as IDictionary;
            if (dictionary != null)
            {
                var converted = new Dictionary<string, object>();
                foreach (DictionaryEntry entry in dictionary)
                    converted.Add((string)entry.Key, ToJsonValue(entry.Value, depth + 1));
                return converted;
            }
            IList list = value as IList;
            if (list != null)
            {
                var converted = new object[list.Count];
                for (int i = 0; i < list.Count; i++) converted[i] = ToJsonValue(list[i], depth + 1);
                return converted;
            }
            var fields = new Dictionary<string, object>();
            foreach (FieldInfo field in JsonFields(type))
                fields.Add(field.Name, ToJsonValue(field.GetValue(value), depth + 1));
            return fields;
        }

        private static object FromJsonValue(object value, System.Type type, int depth)
        {
            if (depth > 32) throw new InvalidDataException("JSON nesting is too deep.");
            if (value == null) return type.IsValueType ? Activator.CreateInstance(type) : null;
            if (type == typeof(object)) return value;
            if (type.IsEnum) return Enum.ToObject(type, Convert.ChangeType(value, Enum.GetUnderlyingType(type), CultureInfo.InvariantCulture));
            if (type == typeof(string) || type.IsPrimitive || type == typeof(decimal))
                return Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
            IList list = value as IList;
            if (type.IsArray)
            {
                if (list == null) throw new InvalidDataException("Expected a JSON array.");
                System.Type itemType = type.GetElementType();
                Array converted = Array.CreateInstance(itemType, list.Count);
                for (int i = 0; i < list.Count; i++) converted.SetValue(FromJsonValue(list[i], itemType, depth + 1), i);
                return converted;
            }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                if (list == null) throw new InvalidDataException("Expected a JSON array.");
                IList converted = (IList)Activator.CreateInstance(type);
                System.Type itemType = type.GetGenericArguments()[0];
                foreach (object item in list) converted.Add(FromJsonValue(item, itemType, depth + 1));
                return converted;
            }
            var dictionary = value as IDictionary<string, object>;
            if (dictionary == null) throw new InvalidDataException("Expected a JSON object.");
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>)
                && type.GetGenericArguments()[0] == typeof(string))
            {
                IDictionary converted = (IDictionary)Activator.CreateInstance(type);
                System.Type itemType = type.GetGenericArguments()[1];
                foreach (KeyValuePair<string, object> item in dictionary)
                    converted.Add(item.Key, FromJsonValue(item.Value, itemType, depth + 1));
                return converted;
            }
            // JsonUtility.FromJson does not execute constructors or field initializers.
            // This also prevents a missing GroupID from inheriting the four-machine
            // marker installed by the patched RecruitInfo constructor.
            object result = type.IsValueType ? Activator.CreateInstance(type) : FormatterServices.GetUninitializedObject(type);
            foreach (FieldInfo field in JsonFields(type))
            {
                object raw;
                if (dictionary.TryGetValue(field.Name, out raw))
                    field.SetValue(result, FromJsonValue(raw, field.FieldType, depth + 1));
            }
            return result;
        }

        private static FieldInfo[] JsonFields(System.Type type)
        {
            lock (FieldCache)
            {
                FieldInfo[] cached;
                if (FieldCache.TryGetValue(type, out cached)) return cached;
                var fields = new List<FieldInfo>();
                for (System.Type current = type; current != null && current != typeof(object); current = current.BaseType)
                {
                    foreach (FieldInfo field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (field.IsStatic || field.IsLiteral || field.IsInitOnly || field.IsNotSerialized) continue;
                        bool include = field.IsPublic;
                        if (!include)
                            foreach (CustomAttributeData attribute in field.GetCustomAttributesData())
                                if (attribute.AttributeType.FullName == "UnityEngine.SerializeField") include = true;
                        if (include) fields.Add(field);
                    }
                }
                cached = fields.ToArray();
                FieldCache.Add(type, cached);
                return cached;
            }
        }

        private static bool IsBinary(Command command)
        {
            return command == Command.ClientPlayInfo || command == Command.PartyPlayInfo || command == Command.PartyMemberInfo
                || command == Command.SettingHostAddress || command == Command.AdvocateDelivery;
        }

        private static System.Type CommandType(Command command)
        {
            int id = (int)command;
            if (id <= 0 || id >= 32 || (id >= 2 && id <= 5))
                throw new InvalidDataException("Unknown PartyLink command " + id + ".");
            // The game also has older nested PartyLink.Party DTOs. The active packet
            // implementation uses Manager.Party.Party and must not select those aliases.
            Assembly assembly = typeof(ICommandParam).Assembly;
            string name = command.ToString();
            System.Type type = assembly.GetType("Manager.Party.Party." + name)
                ?? assembly.GetType("PartyLink." + name)
                ?? assembly.GetType("PartyLink.Setting+" + name)
                ?? assembly.GetType("PartyLink.Advertise+" + name);
            if (type == null || !typeof(ICommandParam).IsAssignableFrom(type))
                throw new InvalidDataException("No payload type for PartyLink command " + id + ".");
            return type;
        }

        internal static void ValidateLength(int length)
        {
            if (length < 20 || length > MaxPacketSize || ((length - 4) & 15) != 0)
                throw new InvalidDataException("Invalid PartyLink packet length " + length + ".");
        }

        private static void ValidatePadding(byte[] raw, int position)
        {
            if (position < 0 || position > raw.Length || raw.Length - position > 15)
                throw new InvalidDataException("Invalid PartyLink payload length.");
            for (int i = position; i < raw.Length; i++)
                if (raw[i] != 0) throw new InvalidDataException("Nonzero PartyLink padding.");
        }

        internal static uint ReadUInt32(byte[] buffer, int offset)
        {
            return (uint)(buffer[offset] | buffer[offset + 1] << 8 | buffer[offset + 2] << 16 | buffer[offset + 3] << 24);
        }

        private static void WriteUInt32(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
            buffer[offset + 2] = (byte)(value >> 16);
            buffer[offset + 3] = (byte)(value >> 24);
        }
    }

    public sealed class PartyWireFramer
    {
        private readonly byte[] buffer = new byte[PartyWireCodec.MaxPacketSize];
        private int buffered;
        public int BufferedBytes { get { return buffered; } }

        public IEnumerable<PartyWirePacket> Feed(byte[] data)
        {
            if (data == null) throw new ArgumentNullException("data");
            return Feed(data, 0, data.Length);
        }

        public IEnumerable<PartyWirePacket> Feed(byte[] data, int offset, int count)
        {
            if (data == null) throw new ArgumentNullException("data");
            if (offset < 0 || count < 0 || offset > data.Length - count) throw new ArgumentOutOfRangeException("count");
            var packets = new List<PartyWirePacket>();
            try
            {
                while (count > 0)
                {
                    int needed = buffered < 4 ? 4 : checked((int)PartyWireCodec.ReadUInt32(buffer, 0));
                    if (buffered >= 4) PartyWireCodec.ValidateLength(needed);
                    int take = Math.Min(count, needed - buffered);
                    Buffer.BlockCopy(data, offset, buffer, buffered, take);
                    offset += take;
                    count -= take;
                    buffered += take;
                    if (buffered >= 4)
                    {
                        int packetLength = checked((int)PartyWireCodec.ReadUInt32(buffer, 0));
                        PartyWireCodec.ValidateLength(packetLength);
                        if (buffered == packetLength)
                        {
                            var packet = new byte[packetLength];
                            Buffer.BlockCopy(buffer, 0, packet, 0, packetLength);
                            buffered = 0;
                            packets.Add(PartyWireCodec.Decode(packet));
                        }
                    }
                }
            }
            catch
            {
                buffered = 0;
                throw;
            }
            return packets;
        }
    }
}
