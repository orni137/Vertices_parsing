mergeInto(LibraryManager.library, {
    OpenTextFileDialog: function () {
        var input = document.createElement("input");
        input.type = "file";
        input.accept = ".log,text/plain";

        input.onchange = function () {
            if (!input.files || input.files.length === 0)
                return;

            var reader = new FileReader();
            SendMessage("SceneFromFile", "OnTextFileReadStarted");

            reader.onload = function () {
                SendMessage(
                    "SceneFromFile",
                    "OnTextFileLoaded",
                    reader.result
                );
            };

            reader.onerror = function () {
                SendMessage(
                    "SceneFromFile",
                    "OnTextFileError",
                    "Could not read the selected file."
                );
            };

            reader.readAsText(input.files[0], "UTF-8");
        };

        input.click();
    }
});
