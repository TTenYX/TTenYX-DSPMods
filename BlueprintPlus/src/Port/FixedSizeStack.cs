using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;

namespace BlueprintTweaks
{
    /// <summary>
    /// A bounded LIFO buffer. Once full, a push overwrites the oldest entry.
    /// Index 0, <see cref="Peek"/>/<see cref="Pop"/> and enumeration all refer
    /// to the most recently pushed item.
    /// </summary>
    [Serializable]
    public class FixedSizeStack<T> : ICollection, IReadOnlyCollection<T>
    {
        private T[] slots;
        private int top;
        private int count;
        private int version;
        private object syncRoot;

        public FixedSizeStack(int size)
        {
            if (size <= 0)
                throw new ArgumentOutOfRangeException(nameof(size), "A stack needs a positive capacity.");
            slots = new T[size];
            top = -1;
        }

        public int Count => count;

        public int Size => slots.Length;

        public bool IsSynchronized => false;

        public object SyncRoot => LazyInitializer.EnsureInitialized(ref syncRoot);

        public T this[int index]
        {
            get
            {
                if ((uint)index >= (uint)count)
                    throw new ArgumentOutOfRangeException(nameof(index));
                return slots[SlotOf(index)];
            }
        }

        public void Push(T item)
        {
            top++;
            if (top == slots.Length)
                top = 0;

            slots[top] = item;
            if (count < slots.Length)
                count++;
            version++;
        }

        public T Pop()
        {
            if (count == 0)
                throw new InvalidOperationException("The stack is empty.");

            T item = slots[top];
            slots[top] = default(T);
            version++;
            count--;

            if (count == 0)
            {
                top = -1;
            }
            else
            {
                top--;
                if (top < 0)
                    top = slots.Length - 1;
            }

            return item;
        }

        public T Peek()
        {
            if (count == 0)
                throw new InvalidOperationException("The stack is empty.");
            return slots[top];
        }

        public void Clear()
        {
            Array.Clear(slots, 0, slots.Length);
            top = -1;
            count = 0;
            version++;
        }

        public bool Contains(T item)
        {
            EqualityComparer<T> comparer = EqualityComparer<T>.Default;
            for (int i = 0; i < count; i++)
            {
                if (comparer.Equals(slots[SlotOf(i)], item))
                    return true;
            }
            return false;
        }

        public void CopyTo(Array array, int index)
        {
            if (array == null)
                throw new ArgumentNullException(nameof(array));
            if (array.Rank != 1)
                throw new ArgumentException("Only single-dimensional arrays are supported.", nameof(array));
            if (array.GetLowerBound(0) != 0)
                throw new ArgumentException("Arrays with a non-zero lower bound are not supported.", nameof(array));
            if (index < 0 || index > array.Length)
                throw new ArgumentOutOfRangeException(nameof(index));
            if (array.Length - index < count)
                throw new ArgumentException("The destination array is too small.", nameof(array));

            T[] snapshot = new T[count];
            for (int i = 0; i < count; i++)
                snapshot[i] = slots[SlotOf(i)];

            try
            {
                Array.Copy(snapshot, 0, array, index, count);
            }
            catch (ArrayTypeMismatchException)
            {
                throw new ArgumentException($"The destination array cannot store values of type {typeof(T)}.", nameof(array));
            }
        }

        public IEnumerator<T> GetEnumerator()
        {
            return new Enumerator(this);
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        private int SlotOf(int offsetFromTop)
        {
            int slot = top - offsetFromTop;
            return slot < 0 ? slot + slots.Length : slot;
        }

        [Serializable]
        private struct Enumerator : IEnumerator<T>
        {
            private readonly FixedSizeStack<T> owner;
            private readonly int expectedVersion;
            private int index;
            private T current;

            internal Enumerator(FixedSizeStack<T> stack)
            {
                owner = stack;
                expectedVersion = stack.version;
                index = -1;
                current = default(T);
            }

            public T Current
            {
                get
                {
                    if (index < 0 || index >= owner.count)
                        throw new InvalidOperationException("Enumeration has either not started or has already finished.");
                    return current;
                }
            }

            object IEnumerator.Current => Current;

            public bool MoveNext()
            {
                if (expectedVersion != owner.version)
                    throw new InvalidOperationException("The stack was modified during enumeration.");

                if (index + 1 >= owner.count)
                {
                    index = owner.count;
                    current = default(T);
                    return false;
                }

                index++;
                current = owner[index];
                return true;
            }

            void IEnumerator.Reset()
            {
                if (expectedVersion != owner.version)
                    throw new InvalidOperationException("The stack was modified during enumeration.");
                index = -1;
                current = default(T);
            }

            public void Dispose()
            {
                index = -1;
                current = default(T);
            }
        }
    }
}
