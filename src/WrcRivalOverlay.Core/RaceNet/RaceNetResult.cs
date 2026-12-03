using System.Diagnostics.CodeAnalysis;

namespace WrcRivalOverlay.Core.RaceNet
{
    /// <summary>Why a RaceNet call gave no value.</summary>
    public enum RaceNetFailure
    {
        None,

        /// <summary>No access token, or RaceNet refused a freshly renewed one. The Driver has to sign in again.</summary>
        SignIn,

        /// <summary>The request failed: a network error, an error status or a slow-down answer.</summary>
        Request,

        /// <summary>RaceNet answered, but not with anything the client can read.</summary>
        Malformed,
    }

    /// <summary>The outcome of one client call. Client calls never throw for RaceNet's sake; they return this.</summary>
    [SuppressMessage("Design", "CA1000:Do not declare static members on generic types",
        Justification = "Failed takes no argument of type T, so a non-generic factory would still need T named at every call.")]
    public sealed class RaceNetResult<T>
    {
        private RaceNetResult(T? value, RaceNetFailure failure, string? error)
        {
            Value = value;
            Failure = failure;
            Error = error;
        }

        public bool IsSuccess => Failure == RaceNetFailure.None;

        /// <summary>The value on success. It can still be null where the call says so, as for a result without splits.</summary>
        public T? Value { get; }

        public RaceNetFailure Failure { get; }

        /// <summary>A short description for the status line. Never holds a token.</summary>
        public string? Error { get; }

        public static RaceNetResult<T> Success(T? value) => new RaceNetResult<T>(value, RaceNetFailure.None, null);

        public static RaceNetResult<T> Failed(RaceNetFailure failure, string error) => new RaceNetResult<T>(default, failure, error);
    }
}
