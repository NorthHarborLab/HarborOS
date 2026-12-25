import { mount } from "svelte";
import "@harbor/app-sdk/theme.css";
import "./style.css";
import App from "./App.svelte";

mount(App, { target: document.getElementById("app")! });
