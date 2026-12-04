const design = document.getElementById("design");

function connectElgatoStreamDeckSocket(port, uuid, event, appInfo, actionInfo) {
    const action = JSON.parse(actionInfo);
    const language = JSON.parse(appInfo).application.language;
    if (!/^ru\b/i.test(language)) {
        document.documentElement.lang = "en";
        document.querySelector("label").textContent = "Button design";
        design.options[0].textContent = "Classic";
        design.options[1].textContent = "Glass";
    }

    let settings = { ...(action.payload?.settings || {}) };
    const reflect = () => { design.value = settings.design === "glass" ? "glass" : "classic"; };
    reflect();
    const socket = new WebSocket("ws://127.0.0.1:" + port);
    const send = (message) => socket.send(JSON.stringify(message));
    socket.onopen = () => {
        send({ event, uuid });
        send({ event: "getSettings", context: uuid });
        design.disabled = false;
    };
    socket.onclose = () => { design.disabled = true; };
    socket.onmessage = ({ data }) => {
        const message = JSON.parse(data);
        if (message.event === "didReceiveSettings") {
            settings = { ...(message.payload?.settings || {}) };
            reflect();
        }
    };
    design.onchange = () => {
        settings = { ...settings, design: design.value };
        send({ event: "setSettings", context: uuid, payload: settings });
        send({ event: "sendToPlugin", action: action.action, context: uuid,
            payload: { keyContext: action.context, design: settings.design } });
    };
}
