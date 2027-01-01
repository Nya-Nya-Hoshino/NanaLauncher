/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

namespace NanaLauncher.Messages
{
    public class GamePathChangedMessage
    {
        public string GamePath
        {
            get;
        }

        public GamePathChangedMessage(string path) => GamePath = path;
    }
}