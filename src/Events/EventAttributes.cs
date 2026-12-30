using System;

namespace CraftZeroExtension.Events
{
    [AttributeUsage(AttributeTargets.Method)]
    public class EventNameAttribute : Attribute
    {
        public string EventName { get; }

        public EventNameAttribute(string eventName)
        {
            EventName = eventName;
        }
    }

    public interface JSEvent
    {
        string EventName();
    }
}
