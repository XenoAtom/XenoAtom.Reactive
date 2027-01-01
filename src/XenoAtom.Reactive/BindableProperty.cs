// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.ComponentModel;

namespace XenoAtom.Reactive;

/// <summary>
/// For generated code: gets the storage of an object.
/// </summary>
/// <param name="owner">The object.</param>
/// <returns>The storage.</returns>
[EditorBrowsable(EditorBrowsableState.Never)]
public delegate ref BindableStorage BindableStorageGetter(object owner);

/// <summary>
/// For generated code: reads or writes a property of an object.
/// </summary>
/// <param name="owner">The object.</param>
/// <param name="value">Gets the value of the property, or has the one to write.</param>
/// <param name="isWrite">Whether to write the property. It is never <see langword="true"/> for one that is read-only.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public delegate void BindableAccess(object owner, BindableSlot value, bool isWrite);

/// <summary>
/// The accessor of a <see cref="BindableAttribute"/> property. The generator creates it.
/// </summary>
/// <typeparam name="T">The type of the property.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class BindableProperty<T> : BindingAccessor<T>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BindableProperty{T}"/> class.
    /// </summary>
    /// <param name="name">The name of the property.</param>
    /// <param name="id">The number of the property in its storage.</param>
    /// <param name="storage">Gets the storage of an object.</param>
    /// <param name="access">Reads and writes the property. The type of its slot is <typeparamref name="T"/>, which nothing checks.</param>
    /// <param name="isReadOnly">Whether the property can only be read.</param>
    /// <param name="isCorrected">Whether a run can write the property after it has read it.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is not from 0 to 63.</exception>
    public BindableProperty(string name, int id, BindableStorageGetter storage, BindableAccess access, bool isReadOnly, bool isCorrected)
        : base(name, id, storage, access, isReadOnly, isCorrected)
    {
    }

    /// <summary>
    /// Gets the number of the property in its storage.
    /// </summary>
    public new int Id => base.Id;

    /// <summary>
    /// Gets a value indicating whether this is a property of a record, which cannot follow another value. The compiler copies and compares
    /// the fields of a record, and a property that follows another value does not use its field.
    /// </summary>
    public new bool IsInRecord
    {
        get => base.IsInRecord;
        init => base.IsInRecord = value;
    }

    /// <summary>
    /// Gets the <see cref="BindableAttribute.Kind"/> of the property. When it is not 0, the object is an <see cref="IRunNotifier"/>.
    /// </summary>
    public new int Kind
    {
        get => base.Kind;
        init => base.Kind = value;
    }

    /// <inheritdoc/>
    public override T GetValue(object owner)
    {
        T value = default!;
        ReadProperty(owner, BindableSlot.Of(ref value));
        return value;
    }

    /// <inheritdoc/>
    public override void SetValue(object owner, T value) => WriteProperty(owner, BindableSlot.Of(ref value));

    private protected override void AccessOther(ReactiveContext context, object owner, BindableSlot value, bool isWrite) => ThrowNoOther();

    internal override bool TryLook(object owner, out T value)
    {
        var source = GetBoundSource(owner);
        if (!source.IsEmpty)
        {
            (source.Owner as DispatcherObject)?.VerifyAccess();
            return source.GetAccessor<T>().TryLook(source.Owner, out value);
        }

        value = GetValue(owner);
        return true;
    }
}
