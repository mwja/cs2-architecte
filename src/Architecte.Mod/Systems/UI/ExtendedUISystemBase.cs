#nullable enable
// Adapted from Road Builder's Systems/UI/ExtendedUISystemBase.cs
// (https://github.com/JadHajjar/RoadBuilder-CSII, MIT License, Copyright (c) 2024 JadHajjar).
// See THIRD_PARTY_NOTICES.md at the repository root. Changes: Architecte namespace and mod id, trimmed to the
// overloads Architecte uses, no Colossal.Reflection dependency, IJsonReadable check fixed, enum reading
// returns the enum value.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Colossal.UI.Binding;
using Game.UI;
using Unity.Entities;
using UnityEngine;

namespace Architecte.Mod.Systems.UI
{
    public abstract partial class ExtendedUISystemBase : UISystemBase
    {
        private readonly List<Action> _updateCallbacks = new List<Action>();

        protected override void OnUpdate()
        {
            foreach (var action in _updateCallbacks)
            {
                action();
            }

            base.OnUpdate();
        }

        /// <summary>A value binding whose Value can be set any time; it is pushed to the UI on the next update.</summary>
        public ValueBindingHelper<T> CreateBinding<T>(string key, T initialValue)
        {
            var helper = new ValueBindingHelper<T>(new ValueBinding<T?>(Mod.Id, key, initialValue, new GenericUIWriter<T?>()));
            AddBinding(helper.Binding);
            _updateCallbacks.Add(helper.ForceUpdate);
            return helper;
        }

        public TriggerBinding CreateTrigger(string key, Action action)
        {
            var binding = new TriggerBinding(Mod.Id, key, action);
            AddBinding(binding);
            return binding;
        }

        public TriggerBinding<T1> CreateTrigger<T1>(string key, Action<T1> action)
        {
            var binding = new TriggerBinding<T1>(Mod.Id, key, action, GenericUIReader<T1>.Create());
            AddBinding(binding);
            return binding;
        }
    }

    public class ValueBindingHelper<T>
    {
        private readonly object _lock = new object();
        private T? _valueToUpdate;
        private bool _dirty;

        public ValueBinding<T?> Binding { get; }

        public T? Value
        {
            get
            {
                lock (_lock)
                {
                    return _dirty ? _valueToUpdate : Binding.value;
                }
            }
            set
            {
                lock (_lock)
                {
                    _dirty = true;
                    _valueToUpdate = value;
                }
            }
        }

        public ValueBindingHelper(ValueBinding<T?> binding)
        {
            Binding = binding;
        }

        public void ForceUpdate()
        {
            T? value;
            lock (_lock)
            {
                if (!_dirty)
                {
                    return;
                }

                value = _valueToUpdate;
                _dirty = false;
            }

            Binding.Update(value);
        }
    }

    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
    public class ReaderIgnoreAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
    public class WriterIgnoreAttribute : Attribute { }

    /// <summary>Reflection-based JSON writer for plain DTOs (public properties and fields).</summary>
    public class GenericUIWriter<T> : IWriter<T>
    {
        public void Write(IJsonWriter writer, T value)
        {
            WriteGeneric(writer, value);
        }

        private static void WriteObject(IJsonWriter writer, Type type, object obj)
        {
            var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
            var fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance);

            writer.TypeBegin(type.FullName);

            foreach (var propertyInfo in properties.Where(x => !x.IsDefined(typeof(WriterIgnoreAttribute), true)))
            {
                writer.PropertyName(propertyInfo.Name);
                WriteGeneric(writer, propertyInfo.GetValue(obj));
            }

            foreach (var fieldInfo in fields.Where(x => !x.IsDefined(typeof(WriterIgnoreAttribute), true)))
            {
                writer.PropertyName(fieldInfo.Name);
                WriteGeneric(writer, fieldInfo.GetValue(obj));
            }

            writer.TypeEnd();
        }

        private static void WriteGeneric(IJsonWriter writer, object? obj)
        {
            switch (obj)
            {
                case null: writer.WriteNull(); return;
                case IJsonWritable jsonWritable: jsonWritable.Write(writer); return;
                case int i: writer.Write(i); return;
                case bool b: writer.Write(b); return;
                case uint u: writer.Write(u); return;
                case float f: writer.Write(f); return;
                case double d: writer.Write(d); return;
                case string s: writer.Write(s); return;
                case Enum e: writer.Write(Convert.ToInt32(e)); return;
                case Entity entity: writer.Write(entity); return;
                case Color color: writer.Write(color); return;
                case Array array:
                    writer.ArrayBegin(array.Length);
                    for (var i = 0; i < array.Length; i++)
                    {
                        WriteGeneric(writer, array.GetValue(i));
                    }

                    writer.ArrayEnd();
                    return;
                case IEnumerable enumerable:
                    var list = enumerable.Cast<object>().ToList();
                    writer.ArrayBegin(list.Count);
                    foreach (var item in list)
                    {
                        WriteGeneric(writer, item);
                    }

                    writer.ArrayEnd();
                    return;
                default:
                    WriteObject(writer, obj.GetType(), obj);
                    return;
            }
        }
    }

    /// <summary>Reflection-based JSON reader for plain DTOs. Property names must match the JSON keys exactly.</summary>
    public class GenericUIReader<T> : IReader<T>
    {
        private static readonly Dictionary<Type, object> _readers =
            (Dictionary<Type, object>)typeof(ValueReaders).GetField("s_Readers", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null);

        public static IReader<T> Create()
        {
            var type = typeof(T);

            if (_readers.TryGetValue(type, out var valueReader))
            {
                return (IReader<T>)valueReader;
            }

            if (typeof(IJsonReadable).IsAssignableFrom(type))
            {
                return (IReader<T>)Activator.CreateInstance(typeof(ValueReader<>).MakeGenericType(type));
            }

            var reader = new GenericUIReader<T>();
            _readers[type] = reader;
            return reader;
        }

        public void Read(IJsonReader reader, out T value)
        {
            value = (T)ReadGeneric(reader, typeof(T))!;
        }

        private static object? ReadGeneric(IJsonReader reader, Type type)
        {
            if (typeof(IJsonReadable).IsAssignableFrom(type))
            {
                var value = (IJsonReadable)Activator.CreateInstance(type);
                value.Read(reader);
                return value;
            }

            if (type == typeof(int)) { reader.Read(out int v); return v; }
            if (type == typeof(bool)) { reader.Read(out bool v); return v; }
            if (type == typeof(uint)) { reader.Read(out uint v); return v; }
            if (type == typeof(float)) { reader.Read(out float v); return v; }
            if (type == typeof(double)) { reader.Read(out double v); return v; }
            if (type == typeof(string)) { reader.Read(out string v); return v; }
            if (type.IsEnum) { reader.Read(out int v); return Enum.ToObject(type, v); }
            if (type == typeof(Entity)) { reader.Read(out Entity v); return v; }
            if (type == typeof(Color)) { reader.Read(out Color v); return v; }

            if (type.IsArray)
            {
                var elementType = type.GetElementType()!;
                var length = (int)reader.ReadArrayBegin();
                var array = Array.CreateInstance(elementType, length);
                for (var i = 0; i < length; i++)
                {
                    reader.ReadArrayElement((ulong)i);
                    array.SetValue(ReadGeneric(reader, elementType), i);
                }

                reader.ReadArrayEnd();
                return array;
            }

            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                var elementType = type.GenericTypeArguments[0];
                var length = reader.ReadArrayBegin();
                var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elementType));
                for (var i = 0ul; i < length; i++)
                {
                    reader.ReadArrayElement(i);
                    list.Add(ReadGeneric(reader, elementType));
                }

                reader.ReadArrayEnd();
                return list;
            }

            return ReadObject(reader, type);
        }

        private static object ReadObject(IJsonReader reader, Type type)
        {
            var obj = Activator.CreateInstance(type);

            reader.ReadMapBegin();

            foreach (var propertyInfo in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (propertyInfo.CanWrite && !propertyInfo.IsDefined(typeof(ReaderIgnoreAttribute), true) && reader.ReadProperty(propertyInfo.Name))
                {
                    propertyInfo.SetValue(obj, ReadGeneric(reader, propertyInfo.PropertyType));
                }
            }

            foreach (var fieldInfo in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!fieldInfo.IsDefined(typeof(ReaderIgnoreAttribute), true) && reader.ReadProperty(fieldInfo.Name))
                {
                    fieldInfo.SetValue(obj, ReadGeneric(reader, fieldInfo.FieldType));
                }
            }

            reader.ReadMapEnd();
            return obj;
        }
    }
}
