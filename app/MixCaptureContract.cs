using System;

namespace VoiceDock
{
    internal interface IMixCapture : IDisposable
    {
        void Start();
        bool Connected { get; }
        string Status { get; }
    }
}
