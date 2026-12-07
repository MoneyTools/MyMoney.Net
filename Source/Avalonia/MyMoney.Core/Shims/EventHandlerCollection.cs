// Portable copy of WPF/MyMoney/Utilities/EventHandlerCollection.cs with one fix: RaiseEvent walks a snapshot of the
// handlers, so a handler that unsubscribes while the event is raised no longer throws "Collection was modified"
// (saving after deleting an account did). The WPF file can take the same one-line fix, after which this copy goes.

using System;
using System.Collections.Generic;
using System.Windows;

namespace Walkabout.Utilities
{
    /// <summary>
    /// This event handler collection can be used to store event handlers and invoke them.
    /// It is assumed that the event handler is of type EventHandler&lt;T&gt;  This is used 
    /// in the implementation of an event like this:
    /// <code language="C#">
    /// EventHandlerCollection&lt;EventArgs&gt; handlers = new EventHandlerCollection&lt;EventArgs&gt;();
    /// event EventHandler Changed 
    /// {
    ///     add { handlers.Add(value); }
    ///     remove { handlers.Remove(value); }
    /// }
    /// </code>
    /// Then later in the code you can raise this event by doing this:
    /// void OnChanged(object sender, EventArgs e) 
    /// {
    ///     handlers.RaiseEvent(sender, e);
    /// }
    /// </summary>
    /// <typeparam name="T">The type of EventHandlerArgs</typeparam>
    public class EventHandlerCollection<T, Q> where T : Delegate where Q : EventArgs
    {
        private readonly List<T> list = new List<T>();

        public void AddHandler(T h)
        {
            this.list.Add(h);
        }

        public void RemoveHandler(T h)
        {
            this.list.Remove(h);
        }

        public bool HasListeners => this.list.Count > 0;

        public int ListenerCount => this.list.Count;

        /// <summary>
        /// The owner of the event uses this method to raise the event to the registered event handlers.        
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="args"></param>
        public void RaiseEvent(object sender, Q args)
        {
            object[] array = new object[] { sender, args };
            // a snapshot: a handler may add or remove handlers while the event is raised (Avalonia bindings
            // unsubscribe from a deleted row while the change that deleted it is being reported)
            foreach (Delegate d in this.list.ToArray())
            {
                try
                {
                    if (d.Target is DependencyObject)
                    {
                        UiDispatcher.BeginInvoke(d, array);
                    }
                    else
                    {
                        this.Invoke(d, array);
                    }
                }
                catch (System.Reflection.TargetInvocationException e)
                {
                    if (e.InnerException != null)
                    {
                        throw e.InnerException;
                    }
                    throw;
                }
            }
        }

        protected virtual void Invoke(Delegate d, object[] args)
        {
            d.Method.Invoke(d.Target, args);
        }
    }

    public class EventHandlerCollection<Q> : EventHandlerCollection<EventHandler<Q>, Q>
        where Q : EventArgs
    {
    }
}
