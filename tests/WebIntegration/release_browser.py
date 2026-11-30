"""Private WebDriver sessions for local Unity release checks."""
from selenium import webdriver


def open_browser(name, binary=None, driver=None):
    if name == "safari":
        return webdriver.Safari()
    if name == "firefox":
        options = webdriver.FirefoxOptions()
        options.add_argument("-headless")
        options.set_preference("media.volume_scale", "0.0")
        options.set_preference("layout.frame_rate", 60)
        return webdriver.Firefox(options=options)
    if name == "edge":
        from selenium.webdriver.edge.service import Service
        factory, options = webdriver.Edge, webdriver.EdgeOptions()
    elif name == "chrome":
        from selenium.webdriver.chrome.service import Service
        factory, options = webdriver.Chrome, webdriver.ChromeOptions()
    else:
        raise ValueError(name)
    if binary:
        options.binary_location = binary
    options.add_argument("--headless=new")
    options.add_argument("--mute-audio")
    return factory(options=options, service=Service(driver) if driver else None)


# Silence only the dedicated page after any capture branch. Leave browser policies and
# WebAudio sample clocks intact. The operator can continue using other audio sources.
MUTE_PAGE = """
const nativeConnect=AudioNode.prototype.connect;
AudioNode.prototype.connect=function(target,...args) {
    if(this instanceof AudioWorkletNode && target===this.context.destination) {
        const gain=this.context.createGain();
        gain.gain.value=0;
        nativeConnect.call(this,gain);
        nativeConnect.call(gain,target);
        return target;
    }
    return nativeConnect.call(this,target,...args);
};
"""
