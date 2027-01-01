/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using CommunityToolkit.Mvvm.Messaging.Messages;

namespace NanaLauncher.Messages
{
    public class PageOverlayTargetOpacityChangedMessage : ValueChangedMessage<double>
    {
        public PageOverlayTargetOpacityChangedMessage(double opacity) : base(opacity)
        {
        }
    }
}